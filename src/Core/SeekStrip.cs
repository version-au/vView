using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LibVLCSharp.Shared;
using MediaPlayer = LibVLCSharp.Shared.MediaPlayer;

namespace vView.Core
{
    /// <summary>
    /// The seek bar's pictures for a video file: a second, silent VLC player (on VLC's engine, its own thread, no window) jumps to the
    /// nearest keyframe of evenly spaced spots and keeps a small picture of each - first a few across the whole video, then the gaps
    /// between (so pointing anywhere soon shows something), a spot pointed at going first. When every spot has its picture the player
    /// closes (a 4K decoder holds a few hundred MB). Measured on V's PC (2026-12-09): about 50 ms a picture, 2-3 s of processor time and
    /// ~200 MB read for a whole film.
    /// - AV1: VLC 3.0's graphics-card decoder took 10-bit AV1 for 8-bit (broken pictures) and dav1d with its usual threads stuck after a
    ///   few jumps; dav1d on one thread is right, so it's asked for first (":codec=dav1d,any" - anything else falls through to avcodec).
    /// - Never on the window's thread: the player is made, used and closed on this one; VLC's callbacks only copy the picture.
    /// </summary>
    public sealed class SeekStrip : IDisposable
    {
        /// <summary>The pictures' width in pixels.</summary>
        public const int PictureWidth = 192;
        const int MaxHeight = 400;

        readonly LibVLC _vlc;
        readonly string _path;
        readonly bool _hardware;
        readonly long _length;
        readonly BitmapSource[] _pictures;
        readonly List<int> _order = new List<int>();
        readonly Thread _thread;
        readonly AutoResetEvent _shown = new AutoResetEvent(false);
        volatile bool _stop;
        int _wanted = -1, _done;

        // the picture VLC hands over (written in its callbacks)
        IntPtr _buffer;
        uint _width, _height;
        byte[] _last;
        readonly object _lastLock = new object();
        // kept here so the garbage collector never takes them while VLC holds them
        MediaPlayer.LibVLCVideoFormatCb _formatCb;
        MediaPlayer.LibVLCVideoLockCb _lockCb;
        MediaPlayer.LibVLCVideoDisplayCb _displayCb;

        /// <summary>A picture is ready (on the strip's thread): its spot.</summary>
        public event Action<int> PictureReady;

        public string Path { get { return _path; } }
        public int Count { get { return _pictures.Length; } }
        public int Done { get { return Volatile.Read(ref _done); } }
        /// <summary>Why it stopped early (null = it hasn't, or it finished).</summary>
        public string Failed { get; private set; }

        public SeekStrip(LibVLC vlc, string path, long lengthMs, bool hardware)
        {
            _vlc = vlc;
            _path = path;
            _hardware = hardware;
            _length = Math.Max(1, lengthMs);
            _pictures = new BitmapSource[SpotsFor(lengthMs)];
            _order = Order(_pictures.Length);
            _thread = new Thread(Work) { IsBackground = true, Name = "Seek bar pictures", Priority = ThreadPriority.BelowNormal };
            _thread.Start();
        }

        /// <summary>How many pictures for a video this long: one every 10 s, at least 10 and at most 240.</summary>
        public static int SpotsFor(long lengthMs) { return (int)Math.Max(10, Math.Min(240, lengthMs / 10000)); }

        /// <summary>
        /// The order the spots are read in: coarse to fine - 0, then halfway, then the quarters, and so on - so the whole video is
        /// covered roughly early and more finely as it goes.
        /// </summary>
        public static List<int> Order(int count)
        {
            var order = new List<int>(count);
            var taken = new bool[count];
            int step = 1;
            while (step * 2 <= count) step *= 2;
            for (; step >= 1; step /= 2)
                for (int i = 0; i < count; i += step)
                    if (!taken[i]) { taken[i] = true; order.Add(i); }
            return order;
        }

        /// <summary>The spot a time falls in.</summary>
        public int SpotAt(long ms) { return (int)Math.Max(0, Math.Min(_pictures.Length - 1, ms * _pictures.Length / _length)); }

        /// <summary>The time a spot's picture is read at (its middle).</summary>
        public long TimeOf(int spot) { return (long)((spot + 0.5) * _length / _pictures.Length); }

        /// <summary>The picture nearest a time (null = none yet); exact = it's that time's own spot.</summary>
        public BitmapSource Nearest(long ms, out bool exact)
        {
            int at = SpotAt(ms);
            BitmapSource b = Real(at);
            exact = b != null;
            if (exact) return b;
            for (int d = 1; d < _pictures.Length; d++)
            {
                if (at - d >= 0 && (b = Real(at - d)) != null) return b;
                if (at + d < _pictures.Length && (b = Real(at + d)) != null) return b;
            }
            return null;
        }

        BitmapSource Real(int spot)
        {
            BitmapSource b = Volatile.Read(ref _pictures[spot]);
            return b == Empty ? null : b;
        }

        /// <summary>The spot for this time is wanted now (pointed at): read before the rest.</summary>
        public void Want(long ms)
        {
            int at = SpotAt(ms);
            if (Volatile.Read(ref _pictures[at]) == null) Volatile.Write(ref _wanted, at);
        }

        /// <summary>Stop (the player closes on the strip's own thread).</summary>
        public void Dispose()
        {
            _stop = true;
            _shown.Set();
        }

        /// <summary>Wait for the player to have closed (before VLC's engine is closed).</summary>
        public bool Join(int ms) { return _thread.Join(ms); }

        void Work()
        {
            MediaPlayer mp = null;
            LibVLCSharp.Shared.Media media = null;
            int fails = 0;
            try
            {
                // let the video being watched get going first
                for (int i = 0; i < 15 && !_stop; i++) Thread.Sleep(100);
                if (_stop) return;
                media = new LibVLCSharp.Shared.Media(_vlc, new Uri(_path));
                foreach (string o in new[] { ":no-audio", ":no-spu", ":no-sub-autodetect-file", ":input-fast-seek", ":avcodec-hw=" + (_hardware ? "any" : "none"),
                                             ":codec=dav1d,any", ":dav1d-thread-frames=1", ":dav1d-thread-tiles=1" })
                    media.AddOption(o);
                mp = new MediaPlayer(media);
                _formatCb = Format;
                _lockCb = (opaque, planes) => { Marshal.WriteIntPtr(planes, _buffer); return IntPtr.Zero; };
                _displayCb = (opaque, picture) =>
                {
                    uint w = _width, h = _height;
                    if (_buffer == IntPtr.Zero || w == 0 || h == 0) return;
                    var copy = new byte[w * h * 4];
                    Marshal.Copy(_buffer, copy, 0, copy.Length);
                    lock (_lastLock) _last = copy;
                    _shown.Set();
                };
                mp.SetVideoFormatCallbacks(_formatCb, null);
                mp.SetVideoCallbacks(_lockCb, null, _displayCb);
                mp.Play();
                if (!_shown.WaitOne(15000) || _stop) { if (!_stop) Failed = "the video didn't open"; return; }
                mp.SetPause(true);
                for (int i = 0; i < 100 && mp.State != VLCState.Paused && !_stop; i++) Thread.Sleep(10);

                int next = 0;
                while (!_stop)
                {
                    // the spot pointed at first, else the next in the coarse-to-fine order
                    int spot = Interlocked.Exchange(ref _wanted, -1);
                    if (spot < 0 || _pictures[spot] != null)
                    {
                        while (next < _order.Count && _pictures[_order[next]] != null) next++;
                        if (next >= _order.Count) break;   // all done
                        spot = _order[next];
                    }
                    lock (_lastLock) _last = null;
                    _shown.Reset();
                    mp.Time = TimeOf(spot);
                    byte[] got = null;
                    if (_shown.WaitOne(4000)) lock (_lastLock) got = _last;
                    if (_stop) break;
                    if (got == null)
                    {
                        if (++fails >= 4) { Failed = "VLC stopped giving pictures"; break; }
                        _pictures[spot] = Empty;   // not tried again
                        continue;
                    }
                    fails = 0;
                    var bmp = BitmapSource.Create((int)_width, (int)_height, 96, 96, PixelFormats.Bgr32, null, got, (int)_width * 4);
                    bmp.Freeze();
                    Volatile.Write(ref _pictures[spot], bmp);
                    Interlocked.Increment(ref _done);
                    try { PictureReady?.Invoke(spot); } catch { }
                    Thread.Sleep(20);   // a breath between pictures: the video being watched comes first
                }
            }
            catch (Exception ex) { Failed = ex.Message; }
            finally
            {
                try { mp?.Stop(); } catch { }
                try { mp?.Dispose(); } catch { }
                try { media?.Dispose(); } catch { }
                if (_buffer != IntPtr.Zero) { Marshal.FreeHGlobal(_buffer); _buffer = IntPtr.Zero; }
                if (Failed != null) Log.Write("Seek bar pictures: " + Failed + " (" + System.IO.Path.GetFileName(_path) + ", " + Done + " of " + Count + ")");
            }
        }

        /// <summary>A spot that couldn't be read: a 1-pixel stand-in, so it isn't tried again; never shown (Nearest skips it).</summary>
        static readonly BitmapSource Empty = MakeEmpty();
        static BitmapSource MakeEmpty()
        {
            var b = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgr32, null, new byte[4], 4);
            b.Freeze();
            return b;
        }

        /// <summary>VLC asks what it should draw into: 32-bit pixels, PictureWidth across at the video's shape.</summary>
        uint Format(ref IntPtr opaque, IntPtr chroma, ref uint width, ref uint height, ref uint pitches, ref uint lines)
        {
            Marshal.Copy(new byte[] { (byte)'R', (byte)'V', (byte)'3', (byte)'2' }, 0, chroma, 4);
            uint h = (uint)Math.Max(2, Math.Min(MaxHeight, Math.Round(PictureWidth * (double)height / Math.Max(1, width)) / 2 * 2));
            width = PictureWidth;
            height = h;
            pitches = PictureWidth * 4;
            lines = h;
            _width = PictureWidth;
            _height = h;
            if (_buffer == IntPtr.Zero) _buffer = Marshal.AllocHGlobal(PictureWidth * 4 * MaxHeight);
            return 1;
        }
    }
}

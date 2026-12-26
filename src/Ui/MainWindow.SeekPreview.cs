using System;
using System.Threading;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using vView.Core;

namespace vView.Ui
{
    /// <summary>
    /// Pointing at (or dragging along) the seek bar: a card over it with the time there and a picture of that moment - for a file, from
    /// SeekStrip (a second, silent VLC player reading small pictures in the background while it plays; Options > Video); for a Jellyfin
    /// video, the server's trickplay pictures (Options > Jellyfin). The time always shows.
    /// </summary>
    public partial class MainWindow
    {
        SeekPreviewWindow _seekPreview;
        SeekStrip _strip;
        /// <summary>The mouse is over the bar (or dragging it), and where along it.</summary>
        bool _seekHover;
        double _seekHoverX;

        void InitSeekPreview()
        {
            SeekBar.MouseMove += (s, e) =>
            {
                if (!SeekBar.IsEnabled) return;
                _seekHover = true;
                _seekHoverX = e.GetPosition(SeekBar).X;
                RefreshSeekPreview();
            };
            SeekBar.MouseLeave += (s, e) => { if (!SeekBar.IsMouseCaptured) HideSeekPreview(); };
            Deactivated += (s, e) => HideSeekPreview();
            LocationChanged += (s, e) => HideSeekPreview();
            StateChanged += (s, e) => HideSeekPreview();
        }

        /// <summary>Every bar update: a file's pictures are read while it plays (and Options > Video wants them); stopped otherwise.</summary>
        void SeekStripTick(long length)
        {
            MediaItem it = _playing;
            bool want = it != null && it.Kind == MediaKind.Video && !it.IsStream && _settings.SeekPreviews && length > 0 && _vlc != null;
            if (_strip != null && (!want || _strip.Path != it.Path)) StopSeekStrip();
            if (want && _strip == null)
            {
                _strip = new SeekStrip(_vlc, it.Path, length, _settings.HardwareDecoding);
                _strip.PictureReady += spot => Dispatcher.BeginInvoke(new Action(RefreshSeekPreview));
            }
        }

        /// <summary>Stop reading pictures (the video changed, it stopped, or they were turned off); the task ends when its player has closed.</summary>
        SeekStrip StopSeekStrip()
        {
            SeekStrip s = _strip;
            _strip = null;
            s?.Dispose();
            return s;
        }

        void HideSeekPreview()
        {
            _seekHover = false;
            _seekPreview?.HideIt();
        }

        /// <summary>The card for where the mouse is on the bar: the time, and the picture if there is one (or its place while it comes).</summary>
        void RefreshSeekPreview()
        {
            if (!_seekHover || _playing == null || !IsVisible || PresentationSource.FromVisual(SeekBar) == null) return;
            if (!SeekBar.IsMouseOver && !SeekBar.IsMouseCaptured && !TestHooks.On) { HideSeekPreview(); return; }
            long length = Interlocked.Read(ref _vLength);
            if (length <= 0) { HideSeekPreview(); return; }
            double w = Math.Max(1, SeekBar.ActualWidth), x = Math.Max(0, Math.Min(w, _seekHoverX));
            long ms = (long)(length * x / w);

            BitmapSource pic = null;
            bool showPic = false;
            double shape = 9 / 16.0;
            JellyfinPlay jf = _playing.Jellyfin;
            if (jf != null)
            {
                Trickplay tp = jf.Trickplay;
                if (_settings.JellyfinTrickplay && tp != null)
                {
                    showPic = true;
                    shape = (double)tp.Height / tp.Width;
                    pic = tp.At(ms, () => Dispatcher.BeginInvoke(new Action(RefreshSeekPreview)));
                }
            }
            else if (_strip != null && _strip.Path == _playing.Path && _strip.Failed == null)
            {
                showPic = true;
                bool exact;
                pic = _strip.Nearest(ms, out exact);
                if (!exact) _strip.Want(ms);
            }

            if (_seekPreview == null)
            {
                _seekPreview = new SeekPreviewWindow(this);
                if (_theme != null) Look.Dress(_seekPreview, _theme, _blur, false);
            }
            try
            {
                Point top = ToScreenDips(SeekBar, new Point(x, 0));
                Point left = ToScreenDips(Root, new Point(0, 0)), right = ToScreenDips(Root, new Point(Root.ActualWidth, 0));
                _seekPreview.ShowAt(top, left.X, right.X, Format.Time(ms), pic, showPic, shape, _chapters.NameAt(ms));
            }
            catch (InvalidOperationException) { }   // not on a screen right now
        }

        Point ToScreenDips(Visual v, Point p)
        {
            Point s = v.PointToScreen(p);   // device pixels
            var src = PresentationSource.FromVisual(this);
            return src?.CompositionTarget != null ? src.CompositionTarget.TransformFromDevice.Transform(s) : s;
        }

        /// <summary>For the tests' dump.</summary>
        string SeekPreviewState()
        {
            Trickplay tp = _playing?.Jellyfin?.Trickplay;
            return "strip=" + (_strip == null ? "-" : _strip.Done + "/" + _strip.Count + (_strip.Failed != null ? " failed: " + _strip.Failed : "")) +
                   " trickplay=" + (tp == null ? "-" : tp.Count + " every " + tp.IntervalMs + " ms, " + tp.Width + "x" + tp.Height) +
                   " shown=" + (_seekPreview?.IsVisible == true) + " time=" + (_seekPreview?.TimeText ?? "-") + " chapter=" + (_seekPreview?.ChapterText ?? "-") + " picture=" + (_seekPreview?.HasPicture == true);
        }
    }
}

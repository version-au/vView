using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using vView.Core;

namespace vView.Ui
{
    /// <summary>
    /// More for a playing video (0.1.36):
    /// - **Timing**: subtitles or sound out of step are moved earlier / later 0.1 s at a time (G / H, Shift+G / Shift+H for the sound,
    ///   and in the Subtitles / Audio track menus). VLC forgets both with each video - and when a stream is opened again, so they're
    ///   set again when it starts playing (VideoStarted).
    /// - **Chapters**: read from VLC once the video's length is known; marks on the seek bar, the name in the seek bar's card, Shift+N /
    ///   Shift+P, and a list in the right-click menu.
    /// - **Picture shape**: A, or the right-click menu (VideoShape). VLC keeps its aspect ratio and crop from one video to the next, so
    ///   a new video sets them back.
    /// - **The small window** (Ctrl+M): this same window made small, without its top bar, kept on top of the others - the video is
    ///   VLC's window inside ours, so it can't be handed to another window while it plays. Dragged by the video itself.
    /// </summary>
    public partial class MainWindow
    {
        // ---- timing ----

        long _subDelayMs, _audioDelayMs;
        const long DelayStep = 100, DelayMost = 30000;

        bool VideoPlayingNow { get { return _mp != null && _playing != null && _playing.Kind == MediaKind.Video; } }

        /// <summary>Move the subtitles (or the sound) earlier / later by byMs; 0 puts them back in step.</summary>
        void NudgeDelay(bool subtitles, long byMs)
        {
            if (!VideoPlayingNow) return;
            long now = subtitles ? _subDelayMs : _audioDelayMs;
            long v = byMs == 0 ? 0 : Math.Max(-DelayMost, Math.Min(DelayMost, now + byMs));
            if (subtitles) _subDelayMs = v; else _audioDelayMs = v;
            Vlc(() => { if (subtitles) _mp.SetSpuDelay(v * 1000); else _mp.SetAudioDelay(v * 1000); });
            Flash(VideoShape.DelayText(subtitles ? "Subtitles" : "Sound", v));
        }

        /// <summary>The timing lines at the end of the Subtitles / Audio track menu: they stay open, so it can be clicked along.</summary>
        void AddTimingItems(ItemsControl menu, bool subtitles)
        {
            if (!VideoPlayingNow) return;
            string what = subtitles ? "Subtitles" : "Sound";
            menu.Items.Add(new Separator());
            var state = new MenuItem { IsEnabled = false };
            var reset = new MenuItem { Header = "Back in step", StaysOpenOnClick = true };
            Action show = () =>
            {
                long v = subtitles ? _subDelayMs : _audioDelayMs;
                state.Header = "Timing: " + VideoShape.DelayText(what, v).Substring(what.Length + 1);
                reset.IsEnabled = v != 0;
            };
            var earlier = new MenuItem { Header = "Earlier by 0.1 s", InputGestureText = subtitles ? "G" : "Shift+G", StaysOpenOnClick = true };
            var later = new MenuItem { Header = "Later by 0.1 s", InputGestureText = subtitles ? "H" : "Shift+H", StaysOpenOnClick = true };
            earlier.Click += (s, e) => { NudgeDelay(subtitles, -DelayStep); show(); };
            later.Click += (s, e) => { NudgeDelay(subtitles, DelayStep); show(); };
            reset.Click += (s, e) => { NudgeDelay(subtitles, 0); show(); };
            show();
            menu.Items.Add(state);
            menu.Items.Add(earlier);
            menu.Items.Add(later);
            menu.Items.Add(reset);
        }

        // ---- a new video, and one that has (re)started ----

        /// <summary>A new video or sound is about to play: timing, chapters and the picture's shape start afresh.</summary>
        void ResetVideoTools()
        {
            _subDelayMs = _audioDelayMs = 0;
            _chapters = new Chapters();
            _videoW = _videoH = 0;
            DrawChapterMarks();
            if (_shape != VideoShape.Own)
            {
                _shape = VideoShape.Own;
                if (_mp != null) Vlc(() => { _mp.AspectRatio = null; _mp.CropGeometry = null; });   // VLC keeps them from the last video
            }
        }

        /// <summary>VLC says it's playing (from its event, by way of the dispatcher): what a reopened stream lost is set again.</summary>
        void VideoStarted()
        {
            if (!VideoPlayingNow) return;
            long sub = _subDelayMs, audio = _audioDelayMs;
            if (sub != 0 || audio != 0)
                Vlc(() => { if (sub != 0) _mp.SetSpuDelay(sub * 1000); if (audio != 0) _mp.SetAudioDelay(audio * 1000); });
        }

        // ---- chapters ----

        Chapters _chapters = new Chapters();
        uint _videoW, _videoH;

        /// <summary>On VLC's worker, once the length is known: the video's chapters and its size, handed to the window.</summary>
        void ReadVideoFacts(MediaItem it, long length, uint vw, uint vh)
        {
            var raw = new List<KeyValuePair<long, string>>();
            try
            {
                var found = _mp.FullChapterDescriptions(-1);
                if (found != null) foreach (var c in found) raw.Add(new KeyValuePair<long, string>(c.TimeOffset, c.Name));
            }
            catch (Exception ex) { Log.Write("Chapters: " + ex.Message); }
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_playing != it) return;
                _videoW = vw;
                _videoH = vh;
                _chapters = Chapters.From(raw, length);
                DrawChapterMarks();
            }));
        }

        /// <summary>A small mark on the seek bar where each chapter starts.</summary>
        void DrawChapterMarks()
        {
            SeekMarks.Children.Clear();
            long length = Interlocked.Read(ref _vLength);
            double w = SeekBar.ActualWidth;
            if (_chapters.Count == 0 || length <= 0 || w <= 0) return;
            foreach (double f in _chapters.Marks(length))
            {
                var r = new Rectangle { Width = 2, Height = 10, RadiusX = 1, RadiusY = 1, Opacity = 0.75 };
                r.SetResourceReference(Shape.FillProperty, "vx.FgDim");
                Canvas.SetLeft(r, Math.Round(w * f) - 1);
                Canvas.SetTop(r, 7);
                SeekMarks.Children.Add(r);
            }
        }

        void SeekToMs(long ms)
        {
            long length = Interlocked.Read(ref _vLength);
            if (length > 0) SeekToFraction((double)ms / length);
        }

        /// <summary>Shift+N / Shift+P: the next chapter, or back one (this one's start when well into it).</summary>
        void ChapterStep(bool next)
        {
            if (!VideoPlayingNow) return;
            if (_chapters.Count == 0) { Flash("This video has no chapters"); return; }
            long now = Interlocked.Read(ref _vTime);
            long to = next ? _chapters.Next(now) : _chapters.Previous(now);
            if (to < 0) { Flash("That's the last chapter"); return; }
            SeekToMs(to);
            Flash(_chapters.NameAt(to) ?? "");
        }

        /// <summary>The right-click menu's Chapters: each with its time, the one playing ticked.</summary>
        MenuItem ChaptersMenu()
        {
            MenuItem top = Item("Chapters", "\uE8FD", null, null);
            int at = _chapters.IndexAt(Interlocked.Read(ref _vTime));
            for (int i = 0; i < _chapters.Count; i++)
            {
                Chapter c = _chapters.List[i];
                var mi = new MenuItem { Header = c.Name.Replace("_", "__"), InputGestureText = Format.Time(c.StartMs), IsCheckable = true, IsChecked = i == at };
                mi.Click += (s, e) => SeekToMs(c.StartMs);
                top.Items.Add(mi);
            }
            return top;
        }

        // ---- the picture's shape ----

        string _shape = VideoShape.Own;

        void SetShape(string shape, bool say)
        {
            if (!VideoPlayingNow) return;
            _shape = shape;
            ApplyShape();
            if (say) Flash(VideoShape.Short(shape));
        }

        void ApplyShape()
        {
            if (_mp == null) return;
            string aspect, crop;
            VideoShape.For(_shape, Video.ActualWidth, Video.ActualHeight, out aspect, out crop);
            Vlc(() => { _mp.AspectRatio = aspect; _mp.CropGeometry = crop; });
        }

        MenuItem ShapeMenu()
        {
            MenuItem top = Item("Picture shape", "\uE799", null, null);
            foreach (string shape in VideoShape.All)
            {
                string pick = shape;
                var mi = new MenuItem { Header = VideoShape.Label(shape), IsCheckable = true, IsChecked = shape == _shape, InputGestureText = shape == VideoShape.After(_shape) ? "A" : "" };
                mi.Click += (s, e) => SetShape(pick, false);
                top.Items.Add(mi);
            }
            return top;
        }

        void InitVideoTools()
        {
            SeekBar.SizeChanged += (s, e) => DrawChapterMarks();
            Video.SizeChanged += (s, e) => { if (VideoShape.FollowsWindow(_shape) && VideoPlayingNow) ApplyShape(); };
        }

        // ---- the small window that stays on top ----

        bool _mini;
        Rect _miniBack;
        WindowState _miniBackState;
        /// <summary>What isn't video in the small window: the strip along its top edge (for resizing) and the bar under the video.</summary>
        const double MiniTop = 6, MiniSide = 6, MiniUnder = 44;

        bool CanMini { get { return Current != null && Current.Kind == MediaKind.Video && !_jfShown; } }

        void Mini_Click(object sender, RoutedEventArgs e) { SetMini(!_mini); }

        void SetMini(bool on)
        {
            if (on == _mini) return;
            if (on)
            {
                if (!CanMini) return;
                StopSlideshow();
                if (_fullScreen) SetFullScreen(false);
                _miniBackState = WindowState == WindowState.Maximized ? WindowState.Maximized : WindowState.Normal;
                _miniBack = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
                Rect work = WorkAreaDips();
                _mini = true;
                if (WindowState != WindowState.Normal) WindowState = WindowState.Normal;
                MinWidth = 260;
                MinHeight = 180;
                ApplyOptions();
                double w = Math.Min(_settings.MiniWidth, work.Width - 32);
                double shape = _videoW > 0 && _videoH > 0 ? (double)_videoH / _videoW : 9 / 16.0;
                double h = Math.Min(work.Height - 32, Math.Round((w - 2 * MiniSide) * Math.Max(0.3, Math.Min(2, shape))) + MiniTop + MiniUnder);
                double left = _settings.MiniLeft ?? double.NaN, top = _settings.MiniTop ?? double.NaN;
                // where it was left, if that's still on this screen; else the screen's bottom right corner
                if (double.IsNaN(left) || double.IsNaN(top) || !work.Contains(new Rect(left, top, w, h)))
                {
                    left = work.Right - w - 16;
                    top = work.Bottom - h - 16;
                }
                Width = w; Height = h; Left = left; Top = top;
                Topmost = true;
            }
            else
            {
                if (WindowState == WindowState.Normal)
                {
                    _settings.MiniWidth = Width;
                    _settings.MiniLeft = Left;
                    _settings.MiniTop = Top;
                    _settings.Normalize();
                    _settings.Save();
                }
                _mini = false;
                Topmost = false;
                if (WindowState != WindowState.Normal) WindowState = WindowState.Normal;
                MinWidth = 480;
                MinHeight = 320;
                Left = _miniBack.Left; Top = _miniBack.Top; Width = _miniBack.Width; Height = _miniBack.Height;
                if (_miniBackState == WindowState.Maximized) WindowState = WindowState.Maximized;
                ApplyOptions();
            }
            UpdateMaximized();
            HideSeekPreview();
        }

        /// <summary>The bar and the top buttons for the small window: only play, the time, the seek bar, mute and "back to the full window".</summary>
        void UpdateMiniBar()
        {
            bool video = Current != null && Current.Kind == MediaKind.Video;
            MiniBtn.Visibility = video ? Visibility.Visible : Visibility.Collapsed;
            MiniBackBtn.Visibility = _mini ? Visibility.Visible : Visibility.Collapsed;
            LoopBtn.Visibility = VolumeBar.Visibility = _mini ? Visibility.Collapsed : Visibility.Visible;
            if (_mini) AudioBtn.Visibility = SubsBtn.Visibility = Visibility.Collapsed;
            StageArea.Margin = _mini ? new Thickness(MiniSide, 0, MiniSide, 0) : new Thickness(10, 0, 10, 0);
            VideoBar.Margin = _mini ? new Thickness(MiniSide, 6, MiniSide, 0) : new Thickness(10, 6, 10, 0);
        }

        /// <summary>
        /// A press on the video in the small window: it drags the window; a press that didn't move it is a click (pause / play), and a
        /// double-click goes back to the full window.
        /// </summary>
        void MiniPress(int clicks)
        {
            if (clicks == 2) { TogglePlay(); SetMini(false); return; }
            double x = Left, y = Top;
            try { DragMove(); } catch (InvalidOperationException) { }
            if (Math.Abs(Left - x) < 1 && Math.Abs(Top - y) < 1) TogglePlay();
        }

        [StructLayout(LayoutKind.Sequential)]
        struct MonRect { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        struct MonInfo { public int Size; public MonRect Monitor, Work; public int Flags; }

        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);
        [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr monitor, ref MonInfo info);

        /// <summary>The work area (no taskbar, no vShell bars) of the screen this window is on, in DIPs.</summary>
        Rect WorkAreaDips()
        {
            try
            {
                var mi = new MonInfo { Size = Marshal.SizeOf<MonInfo>() };
                if (_hwnd != IntPtr.Zero && GetMonitorInfo(MonitorFromWindow(_hwnd, 2 /* nearest */), ref mi))
                {
                    var src = PresentationSource.FromVisual(this);
                    Matrix m = src?.CompositionTarget != null ? src.CompositionTarget.TransformFromDevice : Matrix.Identity;
                    Point a = m.Transform(new Point(mi.Work.Left, mi.Work.Top)), b = m.Transform(new Point(mi.Work.Right, mi.Work.Bottom));
                    return new Rect(a, b);
                }
            }
            catch { }
            return SystemParameters.WorkArea;
        }

        /// <summary>For the tests' dump.</summary>
        string VideoToolsState()
        {
            return "mini=" + _mini + " topmost=" + Topmost + " size=" + Math.Round(Width) + "x" + Math.Round(Height) + " topBar=" + TopBar.Visibility +
                   " miniBtn=" + MiniBtn.Visibility + " miniBack=" + MiniBackBtn.Visibility + " volume=" + VolumeBar.Visibility +
                   " | shape=" + _shape + " | subDelay=" + _subDelayMs + " audioDelay=" + _audioDelayMs +
                   " | chapters=" + _chapters.Count + " marks=" + SeekMarks.Children.Count + " at=" + (_chapters.NameAt(Interlocked.Read(ref _vTime)) ?? "-") +
                   " | video=" + _videoW + "x" + _videoH;
        }
    }
}

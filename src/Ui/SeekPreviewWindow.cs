using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

namespace vView.Ui
{
    /// <summary>
    /// Over the seek bar while it's pointed at or dragged: the picture at that point (the video's own, or Jellyfin's trickplay) and its
    /// time. A small window of its own - a playing video is VLC's window and would cover anything drawn in vView's. Owned by the main
    /// window, never activated, and the mouse goes through it (the bar under it keeps getting the moves).
    /// </summary>
    sealed class SeekPreviewWindow : Window
    {
        readonly Window _main;
        readonly Border _picture;
        readonly Image _image;
        readonly TextBlock _time, _chapter;
        Point _at;   // the point on the bar's top edge it sits over, in screen DIPs
        double _minX, _maxX;   // the main window's left and right edges, screen DIPs

        public SeekPreviewWindow(Window main)
        {
            _main = main;
            Owner = main;
            Title = "vView - seek";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            SizeToContent = SizeToContent.WidthAndHeight;
            IsHitTestVisible = false;

            var card = new Border
            {
                Padding = new Thickness(4),
                Margin = new Thickness(10, 10, 10, 12),   // room for the shadow
                BorderThickness = new Thickness(1),
                Effect = new DropShadowEffect { BlurRadius = 12, ShadowDepth = 2, Opacity = 0.4 }
            };
            card.SetResourceReference(Border.BackgroundProperty, "vx.Popup");
            card.SetResourceReference(Border.BorderBrushProperty, "vx.Line");
            card.SetResourceReference(Border.CornerRadiusProperty, "vx.MenuRadius");
            card.SetResourceReference(TextElement.ForegroundProperty, "vx.Fg");
            var stack = new StackPanel();
            _image = new Image { Stretch = Stretch.UniformToFill };
            RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);
            _picture = new Border { Width = Core.SeekStrip.PictureWidth, CornerRadius = new CornerRadius(4), ClipToBounds = true, Child = _image };
            _picture.SetResourceReference(Border.BackgroundProperty, "vx.Ctrl");
            stack.Children.Add(_picture);
            _chapter = new TextBlock
            {
                FontSize = 11.5, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(8, 3, 8, 0), TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = Core.SeekStrip.PictureWidth - 8, Visibility = Visibility.Collapsed
            };
            _chapter.SetResourceReference(TextBlock.ForegroundProperty, "vx.FgDim");
            stack.Children.Add(_chapter);
            _time =new TextBlock { FontSize = 12.5, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(8, 3, 8, 2) };
            stack.Children.Add(_time);
            card.Child = stack;
            Content = card;

            SourceInitialized += (s, e) =>
            {
                IntPtr h = new WindowInteropHelper(this).Handle;
                SetWindowLong(h, GWL_EXSTYLE, GetWindowLong(h, GWL_EXSTYLE) | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT);
            };
            SizeChanged += (s, e) => Place();
        }

        /// <summary>What it shows now: the time, and a picture (null = the time alone); pictureShape = height / width while none has come yet.</summary>
        public string TimeText { get { return _time.Text; } }
        public string ChapterText { get { return _chapter.Text; } }
        public bool HasPicture { get { return _picture.Visibility == Visibility.Visible && _image.Source != null; } }

        /// <summary>
        /// Show it over a point on the seek bar's top edge (screen DIPs). picture null and showPicture true: the picture's place is kept
        /// (dim) while it's being read, so the card doesn't jump.
        /// </summary>
        public void ShowAt(Point barTop, double minX, double maxX, string time, BitmapSource picture, bool showPicture, double shape, string chapter = null)
        {
            _at = barTop;
            _minX = minX;
            _maxX = maxX;
            _time.Text = time;
            _chapter.Text = chapter ?? "";
            _chapter.Visibility = string.IsNullOrEmpty(chapter) ? Visibility.Collapsed : Visibility.Visible;
            _picture.Visibility = showPicture ? Visibility.Visible : Visibility.Collapsed;
            if (showPicture)
            {
                if (picture != null && picture.PixelWidth > 1) shape = (double)picture.PixelHeight / picture.PixelWidth;
                _picture.Height = Math.Round(Core.SeekStrip.PictureWidth * Math.Max(0.3, Math.Min(1.5, shape)));
                if (!ReferenceEquals(_image.Source, picture)) _image.Source = picture;
            }
            if (!IsVisible) Show();
            Place();
        }

        public void HideIt() { if (IsVisible) Hide(); }

        /// <summary>Centred over the point, its bottom just above the bar, kept inside the main window from side to side.</summary>
        void Place()
        {
            if (!IsVisible || ActualWidth <= 0) return;
            double left = _at.X - ActualWidth / 2;
            left = Math.Max(_minX - 10, Math.Min(_maxX - ActualWidth + 10, left));   // the card's shadow margin may hang over
            Left = left;
            Top = _at.Y - ActualHeight + 8;
        }

        const int GWL_EXSTYLE = -20, WS_EX_NOACTIVATE = 0x08000000, WS_EX_TOOLWINDOW = 0x00000080, WS_EX_TRANSPARENT = 0x00000020;
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);
    }
}

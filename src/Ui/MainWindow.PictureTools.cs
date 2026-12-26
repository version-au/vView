using System;
using System.IO;
using System.Linq;
using System.Printing;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using vView.Core;

namespace vView.Ui
{
    /// <summary>
    /// More for a picture (0.1.36): Ctrl+C copies the picture itself as well as its file (paste into a chat or a document, or into a
    /// folder), Ctrl+S saves it the way it's been turned (PictureSave), Set as wallpaper, and Print (Ctrl+P) - all as it shows, turned.
    /// </summary>
    public partial class MainWindow
    {
        bool PictureShowing { get { return Current != null && Current.Kind == MediaKind.Picture && !Current.IsStream && _bmp != null; } }

        /// <summary>The picture as it shows now: this frame of an animation, turned as it's turned.</summary>
        BitmapSource ShownPicture()
        {
            BitmapSource b = _frames != null && _frame < _frames.Count ? _frames[_frame] : _bmp;
            return PictureSave.Turned(b, Angle);
        }

        // ---- copy ----

        /// <summary>Bigger than this, only the file is copied (the clipboard would hold hundreds of megabytes).</summary>
        const long CopyPixels = 60L * 1000 * 1000;
        /// <summary>Up to this size a PNG goes with it too, for programs that keep its see-through parts.</summary>
        const long CopyPngPixels = 12L * 1000 * 1000;

        void CopyPicture()
        {
            MediaItem it = Current;
            var data = new DataObject();
            data.SetFileDropList(new System.Collections.Specialized.StringCollection { it.Path });
            bool picture = false;
            try
            {
                BitmapSource shown = ShownPicture();
                long pixels = (long)shown.PixelWidth * shown.PixelHeight;
                if (pixels <= CopyPixels)
                {
                    data.SetImage(OnWhite(shown));
                    if (pixels <= CopyPngPixels)
                    {
                        var ms = new MemoryStream();
                        var enc = new PngBitmapEncoder();
                        enc.Frames.Add(BitmapFrame.Create(shown));
                        enc.Save(ms);
                        ms.Position = 0;
                        data.SetData("PNG", ms);
                    }
                    picture = true;
                }
            }
            catch (Exception ex) { Log.Write("Copy picture: " + ex.Message); }
            try
            {
                Clipboard.SetDataObject(data, true);
                Flash(picture ? "Copied - paste the picture, or its file into a folder" : "Copied - paste it in vXplorer or Explorer");
            }
            catch (Exception ex) { Log.Write("Copy: " + ex.Message); Flash("Couldn't copy it - the clipboard is busy"); }
        }

        /// <summary>See-through parts on white: the plain picture on the clipboard has no see-through, and they'd paste black.</summary>
        static BitmapSource OnWhite(BitmapSource b)
        {
            PixelFormat f = b.Format;
            bool alpha = f == PixelFormats.Bgra32 || f == PixelFormats.Pbgra32 || f == PixelFormats.Rgba64 || f == PixelFormats.Prgba64 ||
                         f == PixelFormats.Rgba128Float || f == PixelFormats.Prgba128Float || (b.Palette != null && b.Palette.Colors.Any(c => c.A < 255));
            if (!alpha) return b;
            var dv = new DrawingVisual();
            using (DrawingContext dc = dv.RenderOpen())
            {
                var all = new Rect(0, 0, b.PixelWidth, b.PixelHeight);
                dc.DrawRectangle(Brushes.White, null, all);
                dc.DrawImage(b, all);
            }
            var flat = new RenderTargetBitmap(b.PixelWidth, b.PixelHeight, 96, 96, PixelFormats.Pbgra32);
            flat.Render(dv);
            flat.Freeze();
            return flat;
        }

        // ---- save it turned ----

        void SaveTurned_Click(object sender, RoutedEventArgs e) { SaveTurned(); }

        bool CanSaveTurnedNow { get { return PictureShowing && _frames == null && PictureSave.CanSaveTurned(Current.Path); } }

        void UpdateSaveTurnButton()
        {
            SaveTurnBtn.Visibility = _turn % 360 != 0 && CanSaveTurnedNow ? Visibility.Visible : Visibility.Collapsed;
        }

        async void SaveTurned()
        {
            if (!PictureShowing) return;
            MediaItem it = Current;
            if (!CanSaveTurnedNow) { Flash("vView can't save this kind of picture turned"); return; }
            if (_turn % 360 == 0) { Flash("Turn it first (R), then save"); return; }
            int baseTurn = _baseTurn, turn = _turn;
            bool note = false;
            SaveTurnBtn.IsEnabled = false;
            string error;
            try { error = await Task.Run(() => PictureSave.SaveTurned(it.Path, baseTurn, turn, out note)); }
            finally { SaveTurnBtn.IsEnabled = true; }
            if (error != null) { Flash("Couldn't save it: " + error); return; }
            Log.Write("Saved turned " + (((turn % 360) + 360) % 360) + " degrees (" + (note ? "its orientation note" : "written again") + "): " + it.Path);
            // its thumbnail, and the picture read again: upright by itself now
            it.Thumb = null;
            it.ThumbPending = true;
            int px = (int)Math.Round(96 * VisualTreeHelper.GetDpi(this).DpiScaleX);
            _icons.RequestThumb(it.Path, px, () => _items.Contains(it), img => { it.ThumbPending = false; it.Thumb = img; });
            if (Current == it) ShowAt(_index);
            Flash("Saved turned");
        }

        // ---- wallpaper ----

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool SystemParametersInfo(int action, int param, string value, int flags);

        async void SetAsWallpaper()
        {
            if (!PictureShowing) return;
            MediaItem it = Current;
            try
            {
                string file = it.Path;
                // Windows takes a JPEG / PNG / BMP as it is; anything else, or one that's turned, goes as a copy of how it shows
                if (Angle != 0 || !PictureSave.WallpaperReady(file))
                {
                    BitmapSource shown = ShownPicture();
                    string copy = Path.Combine(Log.Folder, "wallpaper-" + DateTime.Now.Ticks + ".jpg");
                    await Task.Run(() =>
                    {
                        foreach (string old in Directory.GetFiles(Log.Folder, "wallpaper-*.jpg")) { try { File.Delete(old); } catch { } }
                        PictureSave.WriteJpegCopy(shown, copy);
                    });
                    file = copy;
                }
                // never from a test: this is the PC's real wallpaper
                bool ok = TestHooks.On || await Task.Run(() => SystemParametersInfo(0x14 /* SPI_SETDESKWALLPAPER */, 0, file, 1 | 2 /* kept, and tell everyone */));
                Log.Write("Wallpaper: " + file + (ok ? "" : " - Windows refused (" + Marshal.GetLastWin32Error() + ")"));
                Flash(ok ? "Set as your wallpaper" : "Windows wouldn't take it as the wallpaper");
            }
            catch (Exception ex) { Log.Write("Wallpaper: " + ex.Message); Flash("Couldn't set it as the wallpaper"); }
        }

        // ---- print ----

        /// <summary>Windows' print window, then the picture as big as fits the page (the page turned on its side for a wide picture).</summary>
        void PrintPicture()
        {
            if (!PictureShowing) return;
            MediaItem it = Current;
            try
            {
                BitmapSource bmp = ShownPicture();
                var dlg = new PrintDialog();
                try { dlg.PrintTicket.PageOrientation = bmp.PixelWidth > bmp.PixelHeight ? PageOrientation.Landscape : PageOrientation.Portrait; } catch { }
                if (dlg.ShowDialog() != true) return;
                var area = new Rect(0, 0, dlg.PrintableAreaWidth, dlg.PrintableAreaHeight);
                try
                {
                    PageImageableArea can = dlg.PrintQueue.GetPrintCapabilities(dlg.PrintTicket).PageImageableArea;
                    if (can != null && can.ExtentWidth > 0 && can.ExtentHeight > 0) area = new Rect(can.OriginWidth, can.OriginHeight, can.ExtentWidth, can.ExtentHeight);
                }
                catch { }
                double scale = Math.Min(area.Width / bmp.PixelWidth, area.Height / bmp.PixelHeight);
                double w = bmp.PixelWidth * scale, h = bmp.PixelHeight * scale;
                var page = new DrawingVisual();
                using (DrawingContext dc = page.RenderOpen())
                    dc.DrawImage(bmp, new Rect(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h));
                dlg.PrintVisual(page, it.Name);
                Flash("Sent to the printer");
            }
            catch (Exception ex) { Log.Write("Print: " + ex.Message); Flash("Couldn't print it"); }
        }
    }
}

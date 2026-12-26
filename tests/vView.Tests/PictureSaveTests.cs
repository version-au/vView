using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using vView.Core;
using Xunit;

namespace vView.Tests
{
    /// <summary>Saving a picture turned: the orientation note alone for a photo, the picture itself for the rest - and nothing lost.</summary>
    public class PictureSaveTests : IDisposable
    {
        readonly string _dir = Path.Combine(Path.GetTempPath(), "vview-tests-" + Guid.NewGuid().ToString("N"));

        public PictureSaveTests() { Directory.CreateDirectory(_dir); }
        public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

        /// <summary>A picture w x h whose every pixel differs (so a turn shows), sizes in whole JPEG blocks.</summary>
        static BitmapSource Sample(int w, int h)
        {
            var px = new byte[w * h * 3];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int o = (y * w + x) * 3;
                    px[o] = (byte)(x * 255 / w); px[o + 1] = (byte)(y * 255 / h); px[o + 2] = (byte)((x / 16 + y / 16) % 2 * 200);
                }
            var b = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr24, null, px, w * 3);
            b.Freeze();
            return b;
        }

        string Write(string name, BitmapSource bmp, int orientation = 0)
        {
            string path = Path.Combine(_dir, name);
            string ext = Path.GetExtension(name).ToLowerInvariant();
            BitmapEncoder enc = ext == ".png" ? new PngBitmapEncoder() : ext == ".bmp" ? new BmpBitmapEncoder() :
                                ext == ".tif" ? new TiffBitmapEncoder() : (BitmapEncoder)new JpegBitmapEncoder { QualityLevel = 90 };
            BitmapMetadata md = null;
            if (orientation > 0)
            {
                md = new BitmapMetadata("jpg");
                md.SetQuery("/app1/ifd/{ushort=274}", (ushort)orientation);
                md.SetQuery("/app1/ifd/{ushort=271}", "TestCam");
            }
            enc.Frames.Add(BitmapFrame.Create(bmp, null, md, null));
            using (var fs = File.Create(path)) enc.Save(fs);
            return path;
        }

        static byte[] Pixels(string path, out int w, out int h, out int orientation)
        {
            using (var fs = File.OpenRead(path))
            {
                var dec = BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                var f = dec.Frames[0];
                orientation = 0;
                var md = f.Metadata as BitmapMetadata;
                try { if (md != null && md.ContainsQuery("System.Photo.Orientation")) orientation = Convert.ToInt32(md.GetQuery("System.Photo.Orientation")); } catch { }
                var c = new FormatConvertedBitmap(f, PixelFormats.Bgr24, null, 0);
                w = c.PixelWidth; h = c.PixelHeight;
                var px = new byte[w * h * 3];
                c.CopyPixels(px, w * 3, 0);
                return px;
            }
        }

        [Theory]
        [InlineData(0, 1)]
        [InlineData(90, 6)]
        [InlineData(180, 3)]
        [InlineData(270, 8)]
        [InlineData(360, 1)]
        [InlineData(-90, 8)]
        [InlineData(450, 6)]
        public void Orientation_number_for_an_angle_and_back(int angle, int orientation)
        {
            Assert.Equal(orientation, PictureSave.OrientationFor(angle));
            Assert.Equal(((angle % 360) + 360) % 360, PictureSave.AngleOf(orientation));
        }

        [Fact]
        public void Which_pictures_can_be_saved_turned()
        {
            Assert.True(PictureSave.CanSaveTurned(@"c:\a\photo.JPG"));
            Assert.True(PictureSave.CanSaveTurned("scan.tiff"));
            Assert.True(PictureSave.CanSaveTurned("shot.png"));
            Assert.False(PictureSave.CanSaveTurned("anim.gif"));
            Assert.False(PictureSave.CanSaveTurned("pic.webp"));
            Assert.False(PictureSave.CanSaveTurned("raw.cr3"));
        }

        [Fact]
        public void A_photo_with_an_orientation_note_only_has_the_note_changed()
        {
            string path = Write("photo.jpg", Sample(64, 48), 1);
            int w, h, o;
            byte[] before = Pixels(path, out w, out h, out o);
            Assert.Equal(1, o);
            long size = new FileInfo(path).Length;

            bool note;
            Assert.Null(PictureSave.SaveTurned(path, 0, 90, out note));
            Assert.True(note);
            byte[] after = Pixels(path, out w, out h, out o);
            Assert.Equal(6, o);
            Assert.Equal(64, w);                 // the picture itself wasn't touched
            Assert.Equal(before, after);
            Assert.Equal(size, new FileInfo(path).Length);

            // turned again from how it now shows (90): another 180 = 270
            Assert.Null(PictureSave.SaveTurned(path, 90, 180, out note));
            Pixels(path, out w, out h, out o);
            Assert.Equal(8, o);
        }

        [Fact]
        public void A_jpeg_with_no_details_gets_the_note_added_and_its_picture_is_untouched()
        {
            string path = Write("plain.jpg", Sample(64, 48));
            byte[] file = File.ReadAllBytes(path);
            int w, h, o;
            byte[] before = Pixels(path, out w, out h, out o);
            Assert.Equal(0, o);
            bool note;
            Assert.Null(PictureSave.SaveTurned(path, 0, 90, out note));
            Assert.True(note);
            byte[] once = Pixels(path, out w, out h, out o);
            Assert.Equal(6, o);                  // Windows reads the note
            Assert.Equal(64, w);
            Assert.Equal(before, once);
            Assert.Equal(file.Length + 36, new FileInfo(path).Length);   // the file plus the small note, nothing else changed
            Assert.False(File.Exists(path + ".vview-tmp"));

            // from how it now shows (90), three more turns: upright again, the note changed where it is
            for (int turn = 90; turn < 360; turn += 90) Assert.Null(PictureSave.SaveTurned(path, turn, 90, out note));
            Assert.Equal(before, Pixels(path, out w, out h, out o));
            Assert.Equal(1, o);
            Assert.Equal(file.Length + 36, new FileInfo(path).Length);
        }

        [Fact]
        public void A_jpeg_with_details_but_no_note_still_ends_up_turned()
        {
            // camera details without an orientation: the note goes in if there's room, else the picture is written again turned
            string path = Path.Combine(_dir, "nonote.jpg");
            var md = new BitmapMetadata("jpg");
            md.SetQuery("/app1/ifd/{ushort=271}", "TestCam");
            var enc = new JpegBitmapEncoder { QualityLevel = 90 };
            enc.Frames.Add(BitmapFrame.Create(Sample(64, 48), null, md, null));
            using (var fs = File.Create(path)) enc.Save(fs);

            bool note;
            Assert.Null(PictureSave.SaveTurned(path, 0, 90, out note));
            int w, h, o;
            Pixels(path, out w, out h, out o);
            bool sideways = PictureSave.AngleOf(o) == 90;
            Assert.Equal(48, sideways ? h : w);   // as it shows: 48 wide, 64 tall
            Assert.Equal(64, sideways ? w : h);
            Assert.Equal(sideways, note);
        }

        [Theory]
        [InlineData("shot.png")]
        [InlineData("old.bmp")]
        [InlineData("scan.tif")]
        public void Png_bmp_and_tiff_are_written_again_turned(string name)
        {
            string path = Write(name, Sample(40, 24));
            int w, h, o;
            byte[] before = Pixels(path, out w, out h, out o);
            bool note;
            Assert.Null(PictureSave.SaveTurned(path, 0, -90, out note));
            byte[] after = Pixels(path, out w, out h, out o);
            Assert.Equal(24, w);
            Assert.Equal(40, h);
            // turned left: the top right pixel is now the top left
            Assert.Equal(before[(40 - 1) * 3], after[0]);
            Assert.Equal(before[(40 - 1) * 3 + 1], after[1]);
            Assert.Null(PictureSave.SaveTurned(path, 0, 90, out note));
            Assert.Equal(before, Pixels(path, out w, out h, out o));
        }

        [Fact]
        public void Not_turned_or_not_a_kind_it_saves_changes_nothing()
        {
            string path = Write("same.png", Sample(16, 16));
            DateTime stamp = File.GetLastWriteTimeUtc(path);
            bool note;
            Assert.Null(PictureSave.SaveTurned(path, 0, 360, out note));
            Assert.Equal(stamp, File.GetLastWriteTimeUtc(path));
            Assert.NotNull(PictureSave.SaveTurned(Path.Combine(_dir, "x.webp"), 0, 90, out note));
        }

        [Fact]
        public void A_read_only_file_says_so()
        {
            string path = Write("locked.png", Sample(16, 16));
            File.SetAttributes(path, FileAttributes.ReadOnly);
            try
            {
                bool note;
                Assert.Equal("The file is read-only", PictureSave.SaveTurned(path, 0, 90, out note));
            }
            finally { File.SetAttributes(path, FileAttributes.Normal); }
        }

        [Fact]
        public void Turned_as_it_shows_for_copy_print_and_wallpaper()
        {
            BitmapSource b = Sample(40, 24);
            Assert.Same(b, PictureSave.Turned(b, 0));
            BitmapSource t = PictureSave.Turned(b, 90);
            Assert.Equal(24, t.PixelWidth);
            Assert.Equal(40, t.PixelHeight);
            Assert.True(t.IsFrozen);

            // as in the window: decoded on a worker, turned on this thread, written on another
            string file = Write("worker.jpg", b);
            BitmapSource decoded = System.Threading.Tasks.Task.Run(() =>
            {
                using (var fs = File.OpenRead(file))
                {
                    BitmapSource f = BitmapDecoder.Create(fs, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
                    f.Freeze();
                    return f;
                }
            }).Result;
            t = PictureSave.Turned(decoded, 270);
            Assert.Equal(24, t.PixelWidth);
            string to = Path.Combine(_dir, "wall.jpg");
            System.Threading.Tasks.Task.Run(() => PictureSave.WriteJpegCopy(t, to)).Wait();
            int w, h, o;
            Pixels(to, out w, out h, out o);
            Assert.Equal(24, w);
            Assert.True(PictureSave.WallpaperReady("a.jpeg"));
            Assert.False(PictureSave.WallpaperReady("a.webp"));
        }
    }
}

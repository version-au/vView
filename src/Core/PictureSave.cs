using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace vView.Core
{
    /// <summary>
    /// Saving a picture the way it's been turned (R, then Ctrl+S). A JPEG that says which way up it is (the camera's orientation
    /// note - nearly every photo) only has that note changed: nothing of the picture is touched. A JPEG without one is turned by
    /// Windows' JPEG encoder straight from the file. PNG, BMP and TIFF are written again turned (they lose nothing either way).
    /// </summary>
    public static class PictureSave
    {
        static readonly HashSet<string> Jpeg = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".jpe", ".jfif" };
        static readonly HashSet<string> Others = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".png", ".bmp", ".dib", ".tif", ".tiff" };

        /// <summary>The kinds of picture vView can save turned.</summary>
        public static bool CanSaveTurned(string path)
        {
            string ext = Path.GetExtension(path ?? "");
            return Jpeg.Contains(ext) || Others.Contains(ext);
        }

        static int Norm(int angle) { return (angle % 360 + 360) % 360; }

        /// <summary>The camera's orientation number for a picture turned this many degrees clockwise to be upright.</summary>
        public static int OrientationFor(int angle)
        {
            switch (Norm(angle)) { case 90: return 6; case 180: return 3; case 270: return 8; default: return 1; }
        }

        /// <summary>Degrees clockwise to turn a picture with this orientation number (the mirrored ones as their plain turn).</summary>
        public static int AngleOf(int orientation)
        {
            switch (orientation) { case 3: case 4: return 180; case 6: case 5: return 90; case 8: case 7: return 270; default: return 0; }
        }

        const string JpegOrientation = "/app1/ifd/{ushort=274}";

        /// <summary>
        /// Save the picture turned: baseTurn = what its own orientation note says (as vView showed it), turn = what was added with R.
        /// Null when saved, else why not. noteOnly: only the orientation note was changed.
        /// </summary>
        public static string SaveTurned(string path, int baseTurn, int turn, out bool noteOnly)
        {
            noteOnly = false;
            if (!CanSaveTurned(path)) return "vView can't save this kind of picture turned";
            if (Norm(turn) == 0) return null;
            try
            {
                if ((File.GetAttributes(path) & FileAttributes.ReadOnly) != 0) return "The file is read-only";
                bool jpeg = Jpeg.Contains(Path.GetExtension(path));
                if (jpeg && (SetOrientationNote(path, OrientationFor(baseTurn + turn)) || AddOrientationNote(path, OrientationFor(baseTurn + turn))))
                {
                    noteOnly = true;
                    return null;
                }
                if (jpeg) Log.Write("Save turned " + path + ": its details have no room for the orientation note - the picture is written again");

                string tmp = path + ".vview-tmp";
                DateTime made = File.GetCreationTimeUtc(path);
                try
                {
                    using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                    {
                        BitmapDecoder dec = BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.None);
                        if (dec.Frames.Count != 1) return "This file holds more than one picture";
                        BitmapFrame frame = dec.Frames[0];
                        if (jpeg) WriteJpeg(frame, Norm(baseTurn + turn), tmp);
                        else WriteOther(dec, frame, baseTurn, turn, tmp);
                    }
                    File.Move(tmp, path, true);
                    try { File.SetCreationTimeUtc(path, made); } catch { }
                }
                finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
                return null;
            }
            catch (UnauthorizedAccessException) { return "Windows won't let vView change this file"; }
            catch (Exception ex)
            {
                Log.Write("Save turned " + path + ": " + ex.GetType().Name + ": " + ex.Message);
                return ex is IOException ? "The file is in use, or its drive can't be written to" : "The picture couldn't be written";
            }
        }

        /// <summary>Change a JPEG's orientation note where it is; false when it has none (or it can't be changed in place).</summary>
        static bool SetOrientationNote(string path, int orientation)
        {
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    BitmapDecoder dec = BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.Default);
                    var md = dec.Frames[0].Metadata as BitmapMetadata;
                    if (md == null || !md.ContainsQuery(JpegOrientation)) return false;
                    InPlaceBitmapMetadataWriter w = dec.Frames[0].CreateInPlaceBitmapMetadataWriter();
                    w.SetQuery(JpegOrientation, (ushort)orientation);
                    return w.TrySave();
                }
            }
            catch (UnauthorizedAccessException) { throw; }
            catch (IOException) { throw; }
            catch (Exception ex) { Log.Write("Orientation note " + path + ": " + ex.Message); return false; }
        }

        /// <summary>
        /// A JPEG with no camera details at all (a download, a screenshot): a small details block holding only the orientation note is
        /// put in after its header - the picture's own bytes stay exactly as they were. False when it already has camera details (the
        /// note is added there instead, when there's room) or isn't a JPEG inside.
        /// </summary>
        static bool AddOrientationNote(string path, int orientation)
        {
            byte[] b = File.ReadAllBytes(path);
            if (b.Length < 4 || b[0] != 0xFF || b[1] != 0xD8) return false;
            int p = 2, insertAt = 2;
            bool first = true;
            while (p + 4 <= b.Length && b[p] == 0xFF && ((b[p + 1] >= 0xE0 && b[p + 1] <= 0xEF) || b[p + 1] == 0xFE))
            {
                int len = (b[p + 2] << 8) | b[p + 3];
                if (len < 2 || p + 2 + len > b.Length) return false;
                if (b[p + 1] == 0xE1 && len >= 8 && b[p + 4] == 'E' && b[p + 5] == 'x' && b[p + 6] == 'i' && b[p + 7] == 'f') return false;
                if (first && b[p + 1] == 0xE0) insertAt = p + 2 + len;   // after the JFIF header, where other programs put it
                first = false;
                p += 2 + len;
            }
            byte[] note =
            {
                0xFF, 0xE1, 0x00, 0x22, (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0, 0,
                (byte)'I', (byte)'I', 0x2A, 0x00, 0x08, 0x00, 0x00, 0x00,     // little-endian TIFF header, the list starts at 8
                0x01, 0x00,                                                   // one entry
                0x12, 0x01, 0x03, 0x00, 0x01, 0x00, 0x00, 0x00, (byte)orientation, 0x00, 0x00, 0x00,   // 0x0112 orientation, a short, one value
                0x00, 0x00, 0x00, 0x00                                        // no more lists
            };
            string tmp = path + ".vview-tmp";
            DateTime made = File.GetCreationTimeUtc(path);
            try
            {
                using (var o = File.Create(tmp))
                {
                    o.Write(b, 0, insertAt);
                    o.Write(note, 0, note.Length);
                    o.Write(b, insertAt, b.Length - insertAt);
                }
                File.Move(tmp, path, true);
                try { File.SetCreationTimeUtc(path, made); } catch { }
            }
            finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
            return true;
        }

        /// <summary>A JPEG whose details couldn't take the note: turned by the encoder (written again, at high quality), with what else it carries when that can be kept.</summary>
        static void WriteJpeg(BitmapFrame frame, int angle, string to)
        {
            Rotation r = angle == 90 ? Rotation.Rotate90 : angle == 180 ? Rotation.Rotate180 : angle == 270 ? Rotation.Rotate270 : Rotation.Rotate0;
            try
            {
                var enc = new JpegBitmapEncoder { Rotation = r, QualityLevel = 95 };
                enc.Frames.Add(frame);
                using (var o = File.Create(to)) enc.Save(o);
            }
            catch (Exception ex) when (!(ex is IOException) && !(ex is UnauthorizedAccessException))
            {
                var enc = new JpegBitmapEncoder { Rotation = r, QualityLevel = 95 };
                enc.Frames.Add(BitmapFrame.Create(frame, null, null, null));
                using (var o = File.Create(to)) enc.Save(o);
            }
        }

        /// <summary>PNG / BMP / TIFF: written again turned - with its details kept when the encoder takes them, else without (then turned all the way upright).</summary>
        static void WriteOther(BitmapDecoder dec, BitmapFrame frame, int baseTurn, int turn, string to)
        {
            Func<BitmapEncoder> make = () =>
                dec is PngBitmapDecoder ? new PngBitmapEncoder() :
                dec is TiffBitmapDecoder ? new TiffBitmapEncoder() :
                dec is BmpBitmapDecoder ? (BitmapEncoder)new BmpBitmapEncoder() : null;
            if (make() == null) throw new NotSupportedException("not the kind of picture its name says");
            try
            {
                var turned = new TransformedBitmap(frame, new RotateTransform(Norm(turn)));
                var md = frame.Metadata as BitmapMetadata;
                BitmapEncoder enc = make();
                enc.Frames.Add(BitmapFrame.Create(turned, null, md?.Clone(), frame.ColorContexts));
                using (var o = File.Create(to)) enc.Save(o);
            }
            catch (Exception ex) when (!(ex is IOException) && !(ex is UnauthorizedAccessException))
            {
                var turned = new TransformedBitmap(frame, new RotateTransform(Norm(baseTurn + turn)));
                BitmapEncoder enc = make();
                enc.Frames.Add(BitmapFrame.Create(turned));
                using (var o = File.Create(to)) enc.Save(o);
            }
        }

        /// <summary>A picture turned as it shows (angle clockwise).</summary>
        public static BitmapSource Turned(BitmapSource bmp, int angle)
        {
            angle = Norm(angle);
            if (bmp == null || angle == 0) return bmp;
            // a copy of its own: a TransformedBitmap can't be frozen over a picture decoded on another thread (it asks that picture's decoder)
            var t = new CachedBitmap(new TransformedBitmap(bmp, new RotateTransform(angle)), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            t.Freeze();
            return t;
        }

        /// <summary>The picture as a JPEG file (for the wallpaper, when Windows can't use the file itself).</summary>
        public static void WriteJpegCopy(BitmapSource bmp, string to)
        {
            var enc = new JpegBitmapEncoder { QualityLevel = 95 };
            enc.Frames.Add(BitmapFrame.Create(bmp));
            string tmp = to + ".tmp";
            using (var o = File.Create(tmp)) enc.Save(o);
            File.Move(tmp, to, true);
        }

        /// <summary>Whether Windows takes this file as a wallpaper as it is.</summary>
        public static bool WallpaperReady(string path)
        {
            string ext = Path.GetExtension(path ?? "");
            return Jpeg.Contains(ext) || ext.Equals(".png", StringComparison.OrdinalIgnoreCase) || ext.Equals(".bmp", StringComparison.OrdinalIgnoreCase);
        }
    }
}

using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using vView.Core;
using Xunit;

namespace vView.Tests
{
    /// <summary>The seek bar's pictures: the order a file's are read in, and Jellyfin's trickplay sheets (fetched and cut up).</summary>
    public class SeekPreviewTests
    {
        [Theory]
        [InlineData(10)]
        [InlineData(37)]
        [InlineData(240)]
        public void Order_covers_every_spot_once_coarse_first(int count)
        {
            var order = SeekStrip.Order(count);
            Assert.Equal(count, order.Count);
            Assert.Equal(count, order.Distinct().Count());
            Assert.Equal(0, order[0]);
            // the first few are spread across the whole video, not bunched at the start
            int pow = 1;
            while (pow * 2 <= count) pow *= 2;
            Assert.Equal(pow, order[1]);
            Assert.Equal(pow / 2, order[2]);
            Assert.True(order.Take(4).Max() >= count / 2);
        }

        [Fact]
        public void Spots_one_every_ten_seconds_within_limits()
        {
            Assert.Equal(10, SeekStrip.SpotsFor(30_000));
            Assert.Equal(90, SeekStrip.SpotsFor(900_000));
            Assert.Equal(240, SeekStrip.SpotsFor(8_000_000));
        }

        static Trickplay Sample(string server)
        {
            return new Trickplay
            {
                ItemId = "abc", Base = server + "/Videos/abc/Trickplay/320", SourceId = "src1", Token = "secret-token",
                Width = 10, Height = 6, TileWidth = 2, TileHeight = 2, Count = 6, IntervalMs = 10_000
            };
        }

        [Fact]
        public void Trickplay_only_from_the_page_s_own_server()
        {
            Assert.True(Sample("http://192.168.1.20:8096").Valid("http://192.168.1.20:8096"));
            Assert.False(Sample("http://elsewhere.example:8096").Valid("http://192.168.1.20:8096"));   // the token would go elsewhere
            Assert.False(Sample("http://192.168.1.20:9999").Valid("http://192.168.1.20:8096"));
            var zero = Sample("http://a:1"); zero.IntervalMs = 0;
            Assert.False(zero.Valid("http://a:1"));
        }

        [Fact]
        public void Trickplay_picture_number_for_a_time()
        {
            Trickplay t = Sample("http://a:1");
            Assert.Equal(0, t.IndexAt(0));
            Assert.Equal(0, t.IndexAt(9_999));
            Assert.Equal(3, t.IndexAt(35_000));
            Assert.Equal(5, t.IndexAt(999_999));   // past the end: the last
        }

        /// <summary>A sheet of 2 x 2 pictures 10 x 6 px, each one colour (index n = blue n * 60), as a PNG.</summary>
        static byte[] Sheet(int first)
        {
            var px = new byte[20 * 12 * 4];
            for (int y = 0; y < 12; y++)
                for (int x = 0; x < 20; x++)
                {
                    int n = first + (y / 6) * 2 + x / 10, o = (y * 20 + x) * 4;
                    px[o] = (byte)(n * 40); px[o + 1] = 0; px[o + 2] = 0; px[o + 3] = 255;
                }
            var bmp = BitmapSource.Create(20, 12, 96, 96, PixelFormats.Bgra32, null, px, 80);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using (var ms = new MemoryStream()) { enc.Save(ms); return ms.ToArray(); }
        }

        [Fact]
        public void Trickplay_fetches_sheets_with_the_token_in_a_header_and_cuts_them()
        {
            int port;
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start(); port = ((IPEndPoint)probe.LocalEndpoint).Port; probe.Stop();
            string server = "http://localhost:" + port;
            var http = new HttpListener();
            http.Prefixes.Add(server + "/");
            http.Start();
            string auth = null, query = null, path = null;
            var serving = Task.Run(() =>
            {
                while (http.IsListening)
                {
                    HttpListenerContext c;
                    try { c = http.GetContext(); } catch { return; }
                    path = c.Request.Url.AbsolutePath;
                    query = c.Request.Url.Query;
                    auth = c.Request.Headers["Authorization"];
                    byte[] body = path.EndsWith("/1.jpg") ? Sheet(4) : Sheet(0);
                    c.Response.ContentType = "image/jpeg";
                    c.Response.OutputStream.Write(body, 0, body.Length);
                    c.Response.Close();
                }
            });
            try
            {
                Trickplay t = Sample(server);
                var arrived = new ManualResetEventSlim();
                Assert.Null(t.At(35_000, () => arrived.Set()));   // not here yet: fetched
                Assert.True(arrived.Wait(10_000));
                Assert.Equal("/Videos/abc/Trickplay/320/0.jpg", path);
                Assert.Equal("?MediaSourceId=src1", query);
                Assert.Equal("MediaBrowser Token=\"secret-token\"", auth);

                BitmapSource pic = t.At(35_000, null);   // picture 3: the sheet's bottom right
                Assert.NotNull(pic);
                Assert.Equal(10, pic.PixelWidth);
                Assert.Equal(6, pic.PixelHeight);
                var one = new byte[4];
                new FormatConvertedBitmap(pic, PixelFormats.Bgra32, null, 0).CopyPixels(new System.Windows.Int32Rect(5, 3, 1, 1), one, 4, 0);
                Assert.Equal(3 * 40, one[0]);

                arrived.Reset();
                Assert.Null(t.At(45_000, () => arrived.Set()));   // picture 4: on the second sheet
                Assert.True(arrived.Wait(10_000));
                Assert.Equal("/Videos/abc/Trickplay/320/1.jpg", path);
                Assert.NotNull(t.At(45_000, null));
            }
            finally { http.Stop(); }
        }
    }
}

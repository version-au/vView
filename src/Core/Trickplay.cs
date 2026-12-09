using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;

namespace vView.Core
{
    /// <summary>
    /// A Jellyfin video's trickplay pictures (made by the server - Jellyfin 10.9+, trickplay on for the library): sheets of TileWidth x
    /// TileHeight small pictures, one every Interval ms, at /Videos/{id}/Trickplay/{width}/{sheet}.jpg. The bridge sends what the
    /// server says about them and the sign-in token; the token goes in the request's Authorization header - never in an address and
    /// never in the log. The sheets are fetched once each and kept while the video plays.
    /// </summary>
    public sealed class Trickplay
    {
        public string ItemId = "";
        /// <summary>The sheets' folder on the server (…/Videos/{id}/Trickplay/{width}) and the media source they're for.</summary>
        public string Base = "", SourceId = "";
        public string Token = "";
        public int Width, Height, TileWidth, TileHeight, Count;
        public long IntervalMs;

        readonly Dictionary<int, BitmapSource> _sheets = new Dictionary<int, BitmapSource>();
        readonly HashSet<int> _loading = new HashSet<int>();
        readonly Dictionary<long, BitmapSource> _cut = new Dictionary<long, BitmapSource>();
        int _fails;

        static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };

        /// <summary>Sensible numbers, and the sheets on the server vView's page is from (the token never goes anywhere else).</summary>
        public bool Valid(string serverBase)
        {
            if (Width <= 0 || Height <= 0 || TileWidth <= 0 || TileHeight <= 0 || Count <= 0 || IntervalMs <= 0 || Token.Length == 0) return false;
            Uri b, s;
            return Uri.TryCreate(Base, UriKind.Absolute, out b) && Uri.TryCreate(serverBase ?? "", UriKind.Absolute, out s) &&
                   (b.Scheme == "http" || b.Scheme == "https") && string.Equals(b.Host, s.Host, StringComparison.OrdinalIgnoreCase) && b.Port == s.Port;
        }

        int PerSheet { get { return TileWidth * TileHeight; } }
        int Sheets { get { return (Count + PerSheet - 1) / PerSheet; } }

        /// <summary>The picture's number for a time.</summary>
        public int IndexAt(long ms) { return (int)Math.Max(0, Math.Min(Count - 1, ms / IntervalMs)); }

        /// <summary>
        /// The picture for a time, or null while its sheet is being fetched - loaded is called (on a worker) once it's here.
        /// </summary>
        public BitmapSource At(long ms, Action loaded)
        {
            int index = IndexAt(ms), sheet = index / PerSheet;
            BitmapSource whole;
            lock (_sheets)
            {
                if (!_sheets.TryGetValue(sheet, out whole))
                {
                    Load(sheet, loaded);
                    return null;
                }
                BitmapSource cut;
                if (_cut.TryGetValue(index, out cut)) return cut;
                int n = index % PerSheet, x = n % TileWidth * Width, y = n / TileWidth * Height;
                if (x + Width > whole.PixelWidth || y + Height > whole.PixelHeight) return null;
                cut = new CroppedBitmap(whole, new Int32Rect(x, y, Width, Height));
                cut.Freeze();
                _cut[index] = cut;
                return cut;
            }
        }

        /// <summary>Fetch every sheet now, one after another (a film's are a few hundred KB each), so pointing at the bar is instant.</summary>
        public void Prefetch()
        {
            Task.Run(async () =>
            {
                for (int i = 0; i < Sheets && _fails < 3; i++) if (Claim(i)) await Fetch(i);
            });
        }

        /// <summary>Who to tell when a sheet arrives (the bar, while it points at a picture on it).</summary>
        Action _loaded;

        void Load(int sheet, Action loaded)
        {
            _loaded = loaded;
            if (Claim(sheet)) Task.Run(() => Fetch(sheet));
        }

        /// <summary>This sheet isn't here and nobody's fetching it: it's ours to fetch.</summary>
        bool Claim(int sheet)
        {
            lock (_sheets) return _fails < 3 && !_sheets.ContainsKey(sheet) && _loading.Add(sheet);
        }

        async Task Fetch(int sheet)
        {
            BitmapSource bmp = null;
            try
            {
                string url = Base.TrimEnd('/') + "/" + sheet + ".jpg" + (SourceId.Length > 0 ? "?MediaSourceId=" + Uri.EscapeDataString(SourceId) : "");
                using (var req = new HttpRequestMessage(HttpMethod.Get, url))
                {
                    req.Headers.TryAddWithoutValidation("Authorization", "MediaBrowser Token=\"" + Token + "\"");
                    using (HttpResponseMessage r = await Http.SendAsync(req))
                    {
                        if (!r.IsSuccessStatusCode) throw new IOException("the server said " + (int)r.StatusCode);
                        byte[] data = await r.Content.ReadAsByteArrayAsync();
                        var img = new BitmapImage();
                        img.BeginInit();
                        img.CacheOption = BitmapCacheOption.OnLoad;
                        img.StreamSource = new MemoryStream(data);
                        img.EndInit();
                        img.Freeze();
                        bmp = img;
                    }
                }
            }
            catch (Exception ex)
            {
                if (++_fails == 3) Log.Write("Jellyfin trickplay: stopped fetching pictures - " + ex.Message);
            }
            lock (_sheets)
            {
                _loading.Remove(sheet);
                if (bmp != null) _sheets[sheet] = bmp;
            }
            if (bmp != null) try { _loaded?.Invoke(); } catch { }
        }
    }
}

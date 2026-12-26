using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using vView.Core;
using vView.Ui;
using Xunit;

namespace vView.Tests
{
    /// <summary>A video's chapters: the seek bar's marks, the name at a time, previous / next.</summary>
    public class ChaptersTests
    {
        static Chapters Film()
        {
            return Chapters.From(new[]
            {
                new KeyValuePair<long, string>(600_000, "The middle"),
                new KeyValuePair<long, string>(0, "Opening"),
                new KeyValuePair<long, string>(1_200_000, ""),
                new KeyValuePair<long, string>(1_200_000, "twice"),
                new KeyValuePair<long, string>(9_000_000, "past the end")
            }, 1_800_000);
        }

        [Fact]
        public void Sorted_cleaned_and_named()
        {
            Chapters c = Film();
            Assert.Equal(3, c.Count);
            Assert.Equal(new[] { "Opening", "The middle", "Chapter 3" }, c.List.Select(x => x.Name));
        }

        [Fact]
        public void One_chapter_or_none_is_no_chapters()
        {
            Assert.Equal(0, Chapters.From(null, 1000).Count);
            Assert.Equal(0, Chapters.From(new[] { new KeyValuePair<long, string>(0, "Only") }, 60_000).Count);
        }

        [Fact]
        public void The_chapter_at_a_time()
        {
            Chapters c = Film();
            Assert.Equal("Opening", c.NameAt(0));
            Assert.Equal("Opening", c.NameAt(599_999));
            Assert.Equal("The middle", c.NameAt(600_000));
            Assert.Equal("Chapter 3", c.NameAt(1_799_000));
            Assert.Null(new Chapters().NameAt(5));
        }

        [Fact]
        public void Next_and_previous()
        {
            Chapters c = Film();
            Assert.Equal(600_000, c.Next(10_000));
            Assert.Equal(1_200_000, c.Next(600_000));
            Assert.Equal(-1, c.Next(1_500_000));           // in the last one
            Assert.Equal(600_000, c.Previous(700_000));    // well into it: its own start
            Assert.Equal(0, c.Previous(601_000));          // just started: the one before
            Assert.Equal(0, c.Previous(1_000));
        }

        [Fact]
        public void Marks_along_the_bar_skip_the_start()
        {
            List<double> m = Film().Marks(1_800_000);
            Assert.Equal(2, m.Count);
            Assert.Equal(1 / 3.0, m[0], 6);
            Assert.Equal(2 / 3.0, m[1], 6);
            Assert.Empty(Film().Marks(0));
        }
    }

    /// <summary>Picture shape (VLC's aspect ratio and crop for each choice) and the timing words.</summary>
    public class VideoShapeTests
    {
        [Theory]
        [InlineData(VideoShape.Own, null, null)]
        [InlineData(VideoShape.Fill, null, "1280:720")]
        [InlineData(VideoShape.Stretch, "1280:720", null)]
        [InlineData(VideoShape.Wide, "16:9", null)]
        [InlineData(VideoShape.Old, "4:3", null)]
        [InlineData(VideoShape.Cinema, "235:100", null)]
        public void Aspect_and_crop_for_each_shape(string shape, string aspect, string crop)
        {
            string a, c;
            VideoShape.For(shape, 1280.2, 719.6, out a, out c);
            Assert.Equal(aspect, a);
            Assert.Equal(crop, c);
        }

        [Fact]
        public void No_video_area_yet_leaves_it_alone()
        {
            string a, c;
            VideoShape.For(VideoShape.Fill, 0, 0, out a, out c);
            Assert.Null(a);
            Assert.Null(c);
        }

        [Fact]
        public void A_goes_round_every_shape_and_back()
        {
            string s = VideoShape.Own;
            var seen = new List<string>();
            for (int i = 0; i < VideoShape.All.Length; i++) { s = VideoShape.After(s); seen.Add(s); }
            Assert.Equal(VideoShape.Own, s);
            Assert.Equal(VideoShape.All.Length, seen.Distinct().Count());
            Assert.Equal(VideoShape.Own, VideoShape.After("something else"));
            Assert.True(VideoShape.FollowsWindow(VideoShape.Fill));
            Assert.False(VideoShape.FollowsWindow(VideoShape.Wide));
            foreach (string each in VideoShape.All) { Assert.NotEmpty(VideoShape.Label(each)); Assert.StartsWith("Picture: ", VideoShape.Short(each)); }
        }

        [Theory]
        [InlineData(0, "Subtitles in step")]
        [InlineData(300, "Subtitles 0.3 s later")]
        [InlineData(-1250, "Subtitles 1.25 s earlier")]
        [InlineData(2000, "Subtitles 2.0 s later")]
        public void Timing_in_words(long ms, string text)
        {
            Assert.Equal(text, VideoShape.DelayText("Subtitles", ms));
        }
    }

    /// <summary>Which song comes next: down the list, repeat, shuffle.</summary>
    public class MusicOrderTests
    {
        [Fact]
        public void Down_the_list_and_round_with_repeat_all()
        {
            Assert.Equal(1, MusicOrder.Next(3, 0, "Off"));
            Assert.Equal(-1, MusicOrder.Next(3, 2, "Off"));
            Assert.Equal(0, MusicOrder.Next(3, 2, "All"));
            Assert.Equal(-1, MusicOrder.Next(0, -1, "All"));
            Assert.Equal(0, MusicOrder.Previous(3, 1, "Off"));
            Assert.Equal(-1, MusicOrder.Previous(3, 0, "Off"));
            Assert.Equal(2, MusicOrder.Previous(3, 0, "All"));
            Assert.Equal(-1, MusicOrder.Previous(1, 0, "All"));
        }

        [Fact]
        public void Shuffle_plays_each_once_then_stops()
        {
            var songs = new List<string> { "a", "b", "c", "d", "e" };
            var played = new HashSet<string>();
            var rnd = new Random(7);
            var order = new List<string> { "c" };
            string cur = "c";
            while ((cur = MusicOrder.Shuffle(songs, cur, played, "Off", rnd)) != null) order.Add(cur);
            Assert.Equal(5, order.Count);
            Assert.Equal(5, order.Distinct().Count());
        }

        [Fact]
        public void Shuffle_with_repeat_all_starts_over_but_not_with_the_same_song()
        {
            var songs = new List<string> { "a", "b", "c" };
            var played = new HashSet<string>();
            var rnd = new Random(3);
            string cur = "a", last = null;
            for (int i = 0; i < 40; i++)
            {
                last = cur;
                cur = MusicOrder.Shuffle(songs, cur, played, "All", rnd);
                Assert.NotNull(cur);
                Assert.NotEqual(last, cur);
            }
            var one = new List<string> { "only" };
            Assert.Equal("only", MusicOrder.Shuffle(one, "only", new HashSet<string>(), "All", rnd));
            Assert.Null(MusicOrder.Shuffle(one, "only", new HashSet<string>(), "Off", rnd));
        }
    }

    /// <summary>The file types, a folder's order, playlists, what a drop holds.</summary>
    public class MediaTests : IDisposable
    {
        readonly string _dir = Path.Combine(Path.GetTempPath(), "vview-tests-" + Guid.NewGuid().ToString("N"));

        public MediaTests() { Directory.CreateDirectory(_dir); }
        public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

        string Touch(string name)
        {
            string p = Path.Combine(_dir, name);
            Directory.CreateDirectory(Path.GetDirectoryName(p));
            File.WriteAllText(p, "x");
            return p;
        }

        [Fact]
        public void Kinds_by_extension()
        {
            Assert.Equal(MediaKind.Picture, Media.KindOf(@"c:\a\b.JPG"));
            Assert.Equal(MediaKind.Video, Media.KindOf("film.mkv"));
            Assert.Equal(MediaKind.Audio, Media.KindOf("song.flac"));
            Assert.Equal(MediaKind.None, Media.KindOf("notes.txt"));
            Assert.Equal(MediaKind.None, Media.KindOf(null));
            Assert.True(Media.IsPlaylist("mix.M3U8"));
            Assert.False(Media.IsPlaylist("mix.mp3"));
            Assert.Equal(Media.AllTypes.Count(), Media.AllTypes.Select(t => t.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        }

        [Fact]
        public void Addresses_are_not_files()
        {
            Assert.True(Media.IsAddress("rtsp://camera/live"));
            Assert.True(Media.IsAddress("  https://example.com/a.m3u8 "));
            Assert.False(Media.IsAddress(@"C:\films\a.mkv"));
            Assert.False(Media.IsAddress("file:///c:/films/a.mkv"));
            Assert.False(Media.IsAddress("javascript:alert(1)"));
            Assert.False(Media.IsAddress(""));
            Assert.Equal("192.168.2.40 · live/main", Media.StreamName("rtsp://192.168.2.40/live/main"));
            Assert.Equal("example.com", Media.StreamName("https://example.com/"));
        }

        [Fact]
        public void A_picture_brings_its_folder_s_pictures_in_explorer_s_order()
        {
            Touch("10.jpg"); Touch("2.jpg"); Touch("1.png"); Touch("clip.mp4"); Touch("song.mp3"); Touch("notes.txt");
            List<MediaItem> list = Media.Folder(Path.Combine(_dir, "2.jpg"));
            Assert.Equal(new[] { "1.png", "2.jpg", "10.jpg" }, list.Select(i => i.Name));
            // a video plays on its own; a song brings the songs
            Assert.Single(Media.Folder(Path.Combine(_dir, "clip.mp4")));
            Assert.Equal(new[] { "song.mp3" }, Media.Folder(Path.Combine(_dir, "song.mp3")).Select(i => i.Name));
        }

        [Fact]
        public void The_next_and_previous_video_in_the_folder()
        {
            string e1 = Touch("Show E1.mkv"), e2 = Touch("Show E2.mkv"), e10 = Touch("Show E10.mkv");
            Touch("cover.jpg");
            Assert.Equal(e2, Media.Neighbour(e1, true));
            Assert.Equal(e10, Media.Neighbour(e2, true));
            Assert.Null(Media.Neighbour(e10, true));
            Assert.Equal(e2, Media.Neighbour(e10, false));
            Assert.Null(Media.Neighbour(e1, false));
        }

        [Fact]
        public void A_drop_pictures_first_then_the_rest_no_sub_folders()
        {
            Touch("b.mp3"); Touch("a.jpg"); Touch("c.mkv"); Touch("readme.txt"); Touch(@"sub\deep.jpg");
            List<string> files = Media.Dropped(new[] { _dir, Path.Combine(_dir, "a.jpg") });
            Assert.Equal(new[] { "a.jpg", "b.mp3", "c.mkv" }, files.Select(Path.GetFileName));
            Assert.Empty(Media.Dropped(new[] { Path.Combine(_dir, "gone.jpg") }));
        }

        [Fact]
        public void A_playlist_s_songs_that_are_there()
        {
            string a = Touch("a.mp3"), b = Touch(@"more\b.flac");
            Touch("pic.jpg");
            string list = Path.Combine(_dir, "mix.m3u8");
            File.WriteAllText(list, "\uFEFF#EXTM3U\r\n#EXTINF:12,A\r\na.mp3\r\n\r\nmore\\b.flac\r\nmissing.mp3\r\npic.jpg\r\nhttp://example.com/radio.mp3\r\n" +
                                    new Uri(a).AbsoluteUri + "\r\n", new UTF8Encoding(false));
            Assert.Equal(new[] { a, b, a }, Media.ReadPlaylist(list));
        }

        [Fact]
        public void An_old_playlist_that_is_not_utf8_is_read_as_latin1()
        {
            string song = Touch("caf\u00e9.mp3");
            string list = Path.Combine(_dir, "old.m3u");
            File.WriteAllBytes(list, Encoding.Latin1.GetBytes("caf\u00e9.mp3\n"));
            Assert.Equal(new[] { song }, Media.ReadPlaylist(list));
        }

        [Fact]
        public void A_saved_playlist_reads_back()
        {
            string a = Touch("a.mp3"), b = Touch("b.ogg");
            string list = Path.Combine(_dir, "saved.m3u8");
            Media.WritePlaylist(list, new[] { new MediaItem(a), new MediaItem(b), MediaItem.Stream("http://example.com/x") });
            string text = File.ReadAllText(list);
            Assert.StartsWith("#EXTM3U", text);
            Assert.Contains("#EXTINF:-1,a", text);
            Assert.DoesNotContain("example.com", text);
            Assert.Equal(new[] { a, b }, Media.ReadPlaylist(list));
        }
    }

    /// <summary>Settings from an older version or edited by hand are put right; times and sizes as vView words them.</summary>
    public class SettingsAndFormatTests
    {
        [Fact]
        public void Odd_values_go_back_to_the_choices()
        {
            var s = new AppSettings
            {
                SmallPictures = "Huge", Wheel = "Spin", Volume = 140, SlideSeconds = 7, NetworkCaching = 12, JellyfinUpNextSeconds = 5,
                LastFolder = null, RecentStreams = null, UpdateSkip = null, JellyfinServers = null, JellyfinLast = null,
                MiniWidth = 20
            };
            s.Normalize();
            Assert.Equal("Actual", s.SmallPictures);
            Assert.Equal("Zoom", s.Wheel);
            Assert.Equal(80, s.Volume);
            Assert.Equal(5, s.SlideSeconds);
            Assert.Equal(1000, s.NetworkCaching);
            Assert.Equal(20, s.JellyfinUpNextSeconds);
            Assert.Equal("", s.LastFolder);
            Assert.Empty(s.RecentStreams);
            Assert.Empty(s.JellyfinServers);
            Assert.Equal(480, s.MiniWidth);
        }

        [Fact]
        public void Good_values_stay()
        {
            var s = new AppSettings { SmallPictures = "Fill", Wheel = "Browse", Volume = 0, SlideSeconds = 20, NetworkCaching = 3000, JellyfinUpNextSeconds = 30, MiniWidth = 640 };
            s.Normalize();
            Assert.Equal("Fill", s.SmallPictures);
            Assert.Equal("Browse", s.Wheel);
            Assert.Equal(0, s.Volume);
            Assert.Equal(20, s.SlideSeconds);
            Assert.Equal(3000, s.NetworkCaching);
            Assert.Equal(30, s.JellyfinUpNextSeconds);
            Assert.Equal(640, s.MiniWidth);
        }

        [Fact]
        public void The_old_single_jellyfin_server_moves_into_the_list()
        {
            var s = new AppSettings { JellyfinServer = " http://192.168.1.20:8096 " };
            s.JellyfinServers.Add(null);
            s.Normalize();
            Assert.Null(s.JellyfinServer);
            Assert.Single(s.JellyfinServers);
            Assert.Equal("http://192.168.1.20:8096", s.JellyfinServers[0].Address);
            Assert.Equal("http://192.168.1.20:8096", s.JellyfinLast);
            Assert.Same(s.JellyfinServers[0], s.JellyfinPick());
            Assert.Equal("192.168.1.20:8096", s.JellyfinServers[0].Label);
        }

        [Fact]
        public void The_audio_language_s_code()
        {
            Assert.Equal("en", new AppSettings().AudioLanguageCode());
            Assert.Null(new AppSettings { AudioLanguage = "The video's own" }.AudioLanguageCode());
            Assert.Null(new AppSettings { AudioLanguage = "Klingon" }.AudioLanguageCode());
        }

        [Theory]
        [InlineData(0, "0:00")]
        [InlineData(65_000, "1:05")]
        [InlineData(3_600_000, "1:00:00")]
        [InlineData(5_025_000, "1:23:45")]
        [InlineData(-5, "0:00")]
        public void Times(long ms, string text) { Assert.Equal(text, Format.Time(ms)); }

        [Fact]
        public void Sizes_and_stamps()
        {
            Assert.Equal("512 bytes", Format.Size(512));
            Assert.Equal((1.5).ToString("0.0") + " KB", Format.Size(1536));
            Assert.Equal("20 MB", Format.Size(20L * 1024 * 1024));
            Assert.Equal("", Format.Stamp(DateTime.MinValue));
            string stamp = Format.Stamp(new DateTime(2026, 12, 26, 15, 4, 0));
            Assert.Contains("3:04", stamp);       // 12-hour
            Assert.DoesNotContain("15:04", stamp);
        }
    }
}

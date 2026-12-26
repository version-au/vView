using System;
using System.Globalization;

namespace vView.Core
{
    /// <summary>
    /// A video's shape in the window (the right-click menu's Picture shape, or A): as the video is, filling the window (its edges cut
    /// off), stretched to the window, or shown as 16:9 / 4:3 / 2.35:1 whatever the file says. VLC does it with two settings: an aspect
    /// ratio it shows the picture at, and a crop.
    /// </summary>
    public static class VideoShape
    {
        public const string Own = "Own", Fill = "Fill", Stretch = "Stretch", Wide = "16:9", Old = "4:3", Cinema = "2.35:1";

        /// <summary>In the order A goes through them.</summary>
        public static readonly string[] All = { Own, Fill, Stretch, Wide, Old, Cinema };

        public static string Label(string shape)
        {
            switch (shape)
            {
                case Fill: return "Fill the window (cuts the edges off)";
                case Stretch: return "Stretch to the window";
                case Wide: return "16:9";
                case Old: return "4:3";
                case Cinema: return "2.35:1 (cinema)";
                default: return "As the video is";
            }
        }

        /// <summary>The short words shown when A changes it.</summary>
        public static string Short(string shape)
        {
            switch (shape)
            {
                case Fill: return "Picture: filling the window";
                case Stretch: return "Picture: stretched to the window";
                case Wide: case Old: return "Picture: " + shape;
                case Cinema: return "Picture: 2.35:1";
                default: return "Picture: as the video is";
            }
        }

        public static string After(string shape)
        {
            int i = Array.IndexOf(All, shape);
            return All[(i + 1) % All.Length];
        }

        /// <summary>Whether the shape depends on the window's size (set again when it changes).</summary>
        public static bool FollowsWindow(string shape) { return shape == Fill || shape == Stretch; }

        /// <summary>
        /// VLC's aspect ratio and crop for a shape, in a video area viewW x viewH (null = VLC's own). Fill crops the video to the area's
        /// shape; Stretch shows it at the area's shape.
        /// </summary>
        public static void For(string shape, double viewW, double viewH, out string aspect, out string crop)
        {
            aspect = null;
            crop = null;
            int w = (int)Math.Round(viewW), h = (int)Math.Round(viewH);
            string view = w > 0 && h > 0 ? w.ToString(CultureInfo.InvariantCulture) + ":" + h.ToString(CultureInfo.InvariantCulture) : null;
            switch (shape)
            {
                case Fill: crop = view; break;
                case Stretch: aspect = view; break;
                case Wide: aspect = "16:9"; break;
                case Old: aspect = "4:3"; break;
                case Cinema: aspect = "235:100"; break;
            }
        }

        /// <summary>A subtitle / sound timing change in words: "Subtitles 0.3 s later", "Sound in step".</summary>
        public static string DelayText(string what, long ms)
        {
            if (ms == 0) return what + " in step";
            return what + " " + (Math.Abs(ms) / 1000.0).ToString("0.0#", CultureInfo.InvariantCulture) + " s " + (ms > 0 ? "later" : "earlier");
        }
    }
}

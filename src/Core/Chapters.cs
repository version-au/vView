using System;
using System.Collections.Generic;
using System.Linq;

namespace vView.Core
{
    /// <summary>One chapter of a video: where it starts and what it's called.</summary>
    public sealed class Chapter
    {
        public long StartMs;
        public string Name;
    }

    /// <summary>
    /// A video's chapters (VLC reads them from the file - mostly films in .mkv / .mp4): the marks on the seek bar, the name in the
    /// seek bar's card, and the previous / next chapter keys.
    /// </summary>
    public sealed class Chapters
    {
        public readonly List<Chapter> List = new List<Chapter>();

        public int Count { get { return List.Count; } }

        /// <summary>
        /// From what VLC gave (start and name, in any order): sorted, the ones past the end or twice at one spot dropped, the nameless
        /// called "Chapter 3". A video with a single chapter has none worth showing.
        /// </summary>
        public static Chapters From(IEnumerable<KeyValuePair<long, string>> raw, long lengthMs)
        {
            var c = new Chapters();
            if (raw == null) return c;
            long last = -1;
            foreach (var r in raw.OrderBy(r => r.Key))
            {
                if (r.Key < 0 || (lengthMs > 0 && r.Key >= lengthMs) || r.Key == last) continue;
                last = r.Key;
                c.List.Add(new Chapter { StartMs = r.Key, Name = (r.Value ?? "").Trim() });
            }
            if (c.List.Count < 2) { c.List.Clear(); return c; }
            for (int i = 0; i < c.List.Count; i++)
                if (c.List[i].Name.Length == 0) c.List[i].Name = "Chapter " + (i + 1);
            return c;
        }

        /// <summary>The chapter a time is in (-1 = none: no chapters, or before the first one starts).</summary>
        public int IndexAt(long ms)
        {
            int at = -1;
            for (int i = 0; i < List.Count && List[i].StartMs <= ms; i++) at = i;
            return at;
        }

        public string NameAt(long ms)
        {
            int i = IndexAt(ms);
            return i < 0 ? null : List[i].Name;
        }

        /// <summary>Where the next chapter starts, or -1 in the last one.</summary>
        public long Next(long ms)
        {
            int i = IndexAt(ms) + 1;
            return i < List.Count ? List[i].StartMs : -1;
        }

        /// <summary>
        /// Back a chapter: this chapter's start when more than 3 seconds into it (as a song's previous button), else the start of the
        /// one before; the very start from the first one.
        /// </summary>
        public long Previous(long ms)
        {
            int i = IndexAt(ms);
            if (i < 0) return 0;
            if (ms - List[i].StartMs > 3000 || i == 0) return List[i].StartMs;
            return List[i - 1].StartMs;
        }

        /// <summary>Where the marks go along the seek bar (0-1) - not one at the very start.</summary>
        public List<double> Marks(long lengthMs)
        {
            var marks = new List<double>();
            if (lengthMs <= 0) return marks;
            foreach (Chapter c in List)
                if (c.StartMs > 0 && c.StartMs < lengthMs) marks.Add((double)c.StartMs / lengthMs);
            return marks;
        }
    }
}

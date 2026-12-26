using System;
using System.Collections.Generic;
using System.Linq;

namespace vView.Core
{
    /// <summary>Which song comes next: by the list, round again with repeat "All", or at random with shuffle (each once before any again).</summary>
    public static class MusicOrder
    {
        /// <summary>The next one down the list; the first again with repeat "All"; -1 at the end.</summary>
        public static int Next(int count, int index, string repeat)
        {
            if (index + 1 < count) return index + 1;
            return repeat == "All" && count > 0 ? 0 : -1;
        }

        /// <summary>The one before; the last with repeat "All" (and more than one song); -1 at the top.</summary>
        public static int Previous(int count, int index, string repeat)
        {
            if (index > 0) return index - 1;
            return repeat == "All" && count > 1 ? count - 1 : -1;
        }

        /// <summary>
        /// Shuffle's next song: one not played yet (cur now counts as played). When all have been and repeat is "All", they start over -
        /// any but the one that just played (that one again if it's the only song). Null when there's none left.
        /// </summary>
        public static T Shuffle<T>(IList<T> items, T cur, HashSet<T> played, string repeat, Random rnd) where T : class
        {
            played.Add(cur);
            List<T> left = items.Where(i => !played.Contains(i)).ToList();
            if (left.Count == 0 && repeat == "All")
            {
                played.Clear();
                played.Add(cur);
                left = items.Where(i => i != cur).ToList();
                if (left.Count == 0) left.Add(cur);
            }
            return left.Count > 0 ? left[rnd.Next(left.Count)] : null;
        }
    }
}

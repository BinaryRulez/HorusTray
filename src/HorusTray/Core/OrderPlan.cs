using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace HorusTray.Core
{
    /// <summary>
    /// What to remember and what to move. No Windows call here, so everything is covered by --selftest.
    /// An order is a list of keys, left to right. It also holds the icons of programs that are closed: their place stays reserved.
    /// </summary>
    internal static class OrderPlan
    {
        // app-1.2.3, v2.0, 120.0.6099.130 or Name_1.2.3.4_x64__hash: a program that updates itself keeps its place.
        private static readonly Regex VersionInPath = new Regex(@"(?<=[\\_\-v ])\d+(\.\d+)+(?=[\\_\-]|$)", RegexOptions.Compiled);

        /// <summary>What identifies an icon from one start of its program to the next: path without version, then GUID or number.</summary>
        public static string Key(string path, string guid, long uid) =>
            VersionInPath.Replace((path ?? "").ToLowerInvariant(), "*") + "|" + (string.IsNullOrEmpty(guid) ? uid.ToString() : guid.ToLowerInvariant());

        private static string PathOf(string key) => key.Substring(0, key.LastIndexOf('|'));
        private static string IdOf(string key) => key.Substring(key.LastIndexOf('|') + 1);

        /// <summary>Same program, or same GUID declared by another program file.</summary>
        private static bool Related(string a, string b) => PathOf(a) == PathOf(b) || (IdOf(a).StartsWith("{") && IdOf(a) == IdOf(b));

        /// <summary>Adds the icons that are not in the order yet, where Windows shows them.</summary>
        /// <param name="windows">Every icon Windows knows, in the order of Windows.</param>
        /// <param name="live">The icons on screen, left to right.</param>
        /// <returns>True when the order has changed.</returns>
        public static bool AddNew(List<string> order, IList<string> windows, IList<string> live)
        {
            var changed = false;
            foreach (var key in live.Concat(windows).Distinct().ToList())
            {
                if (order.Contains(key)) continue;
                changed = true;

                // Some programs give their icon another number at every start. None of their other icons on screen: it is the same one.
                var twin = order.FirstOrDefault(k => Related(k, key) && !live.Contains(k));
                if (twin != null && !order.Any(k => Related(k, key) && live.Contains(k)))
                {
                    order.Insert(order.IndexOf(twin) + 1, key);
                    order.RemoveAll(k => k != key && Related(k, key) && !windows.Contains(k));
                    continue;
                }
                InsertLike(order, live.Contains(key) ? live : windows, key);
            }
            return changed;
        }

        /// <summary>Makes the order match the screen, without losing the place of the icons that are not there.</summary>
        /// <param name="byHand">The icon the user has moved, when it is known.</param>
        public static bool Learn(List<string> order, IList<string> live, string byHand = null)
        {
            var moved = Misplaced(order, live);
            if (moved.Count > 0 && byHand != null && live.Contains(byHand) && order.Remove(byHand))
            {
                InsertLike(order, live, byHand);
                Learn(order, live);
                return true;
            }
            foreach (var key in moved) order.Remove(key);
            foreach (var key in live.Where(moved.Contains)) InsertLike(order, live, key);
            return moved.Count > 0;
        }

        /// <summary>The index, in the new list, of the only element that has moved. -1 when there is more to it.</summary>
        public static int Moved(ulong[] before, ulong[] now)
        {
            for (var i = 0; i < now.Length; i++)
                if (before.Length == now.Length && before[i] != now[i] && before.Where(id => id != now[i]).SequenceEqual(now.Where(id => id != now[i]))) return i;
            return -1;
        }

        /// <summary>Puts an icon right after another one, or before it.</summary>
        public static void Place(List<string> order, string key, string neighbour, bool after)
        {
            if (key == neighbour || !order.Contains(key) || !order.Contains(neighbour)) return;
            order.Remove(key);
            order.Insert(order.IndexOf(neighbour) + (after ? 1 : 0), key);
        }

        private static void InsertLike(List<string> order, IList<string> model, string key)
        {
            var at = model.IndexOf(key);
            for (var i = at - 1; i >= 0; i--)
                if (order.Contains(model[i])) { order.Insert(order.IndexOf(model[i]) + 1, key); return; }
            for (var i = at + 1; i < model.Count; i++)
                if (order.Contains(model[i])) { order.Insert(order.IndexOf(model[i]), key); return; }
            order.Add(key);
        }

        /// <summary>The fewest icons to move so that the others are already in order (longest increasing subsequence).</summary>
        public static List<string> Misplaced(IList<string> order, IList<string> live)
        {
            var keys = live.Where(order.Contains).ToList();
            var rank = keys.Select(order.IndexOf).ToList();
            var best = new int[keys.Count];
            var previous = new int[keys.Count];
            var last = -1;
            for (var i = 0; i < keys.Count; i++)
            {
                best[i] = 1;
                previous[i] = -1;
                for (var j = 0; j < i; j++)
                    if (rank[j] < rank[i] && best[j] + 1 > best[i]) { best[i] = best[j] + 1; previous[i] = j; }
                if (last < 0 || best[i] > best[last]) last = i;
            }
            var kept = new HashSet<string>();
            for (; last >= 0; last = previous[last]) kept.Add(keys[last]);
            return keys.Where(k => !kept.Contains(k)).ToList();
        }

        /// <summary>The next move: this icon, right after (or before) that one. Null when everything is in place.</summary>
        public static Tuple<string, string, bool> NextMove(IList<string> order, IList<string> live)
        {
            var wrong = Misplaced(order, live);
            if (wrong.Count == 0) return null;
            var key = wrong[0];
            var kept = live.Where(k => order.Contains(k) && !wrong.Contains(k)).ToList();
            var before = kept.LastOrDefault(k => order.IndexOf(k) < order.IndexOf(key));
            return before != null ? Tuple.Create(key, before, true) : Tuple.Create(key, kept[0], false);
        }
    }
}

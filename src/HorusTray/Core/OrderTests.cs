using System;
using System.Collections.Generic;
using System.Linq;

namespace HorusTray.Core
{
    /// <summary>Part of --selftest: the rules of the order. One letter is one icon.</summary>
    internal static class OrderTests
    {
        private static List<string> Keys(string letters) => letters.Select(c => c + "|1").ToList();
        private static string Text(IEnumerable<string> keys) => string.Concat(keys.Select(k => k[0]));

        public static void Run(Action<bool, string> check)
        {
            void Same(string got, string expected, string what) => check(got == expected, what + ": " + got);

            check(OrderPlan.Key(@"C:\A\app-1.2.3\A.exe", null, 1) == OrderPlan.Key(@"C:\a\app-1.10.0\a.exe", null, 1), "an updated program keeps its key");
            check(OrderPlan.Key(@"C:\W\N.App_1.2.3.4_x64__h\a.exe", null, 1) == OrderPlan.Key(@"C:\W\N.App_1.2.4.0_x64__h\a.exe", null, 1), "an updated Store app keeps its key");
            check(OrderPlan.Key(@"C:\a7\a.exe", null, 1) != OrderPlan.Key(@"C:\a8\a.exe", null, 1), "two programs have two keys");

            var order = Keys("ABCD");
            OrderPlan.AddNew(order, Keys("NABCD"), Keys("NAD"));
            Same(Text(order), "NABCD", "a new icon keeps the place where it appears");

            order = Keys("ABCDE");
            check(OrderPlan.Moved(new ulong[] { 1, 2, 3, 4, 5 }, new ulong[] { 4, 1, 2, 3, 5 }) == 0, "the icon moved by hand is found");
            OrderPlan.Learn(order, Keys("DAE"), "D|1");
            Same(Text(order), "DABCE", "a move by hand is learned, closed programs keep their place");

            order = new List<string> { "a|1", "b|10", "c|1" };
            OrderPlan.AddNew(order, new List<string> { "b|11", "a|1", "c|1" }, new List<string> { "b|11", "a|1", "c|1" });
            check(string.Join(" ", order) == "a|1 b|11 c|1", "an icon with another number at each start keeps its place");

            order = new List<string> { "a|1", "b|10", "c|1" };
            OrderPlan.AddNew(order, new List<string> { "b|11", "a|1", "b|10", "c|1" }, new List<string> { "b|11", "a|1", "b|10", "c|1" });
            check(string.Join(" ", order) == "b|11 a|1 b|10 c|1", "the second icon of a program is a new icon");

            order = Keys("ABCD");
            OrderPlan.Place(order, "D|1", "B|1", false);
            Same(Text(order), "ADBC", "a move in the window");

            // Any disorder is put right, in as few moves as possible.
            var random = new Random(1);
            var fine = true;
            for (var n = 0; n < 300; n++)
            {
                order = Keys("ABCDEFGH");
                var live = Keys("ABCDEFG").Where(k => random.Next(4) > 0).OrderBy(k => random.Next()).ToList();
                var left = OrderPlan.Misplaced(order, live).Count;
                for (var move = OrderPlan.NextMove(order, live); move != null && left > 0; move = OrderPlan.NextMove(order, live), left--)
                    OrderPlan.Place(live, move.Item1, move.Item2, move.Item3);
                fine &= left == 0 && live.SequenceEqual(live.OrderBy(k => k));
            }
            check(fine, "300 random disorders are put right in the fewest moves");
        }
    }
}

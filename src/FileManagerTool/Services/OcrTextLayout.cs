using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows;

namespace FileManagerTool.Services
{
    public sealed class OcrTextFragment
    {
        public string Text { get; set; }
        public Rect Bounds { get; set; }
    }

    public static class OcrTextLayout
    {
        public static string Format(IEnumerable<OcrTextFragment> fragments)
        {
            var rows = new List<List<OcrTextFragment>>();
            foreach (var fragment in fragments.Where(item => !string.IsNullOrWhiteSpace(item.Text) && !item.Bounds.IsEmpty && item.Bounds.Height > 0)
                .OrderBy(item => Center(item.Bounds)).ThenBy(item => item.Bounds.Left))
            {
                List<OcrTextFragment> match = null;
                double bestDistance = double.MaxValue;
                foreach (var row in rows)
                {
                    // Use a representative fragment, not a growing union that could bridge adjacent rows.
                    var anchor = row.OrderBy(item => Center(item.Bounds)).ElementAt(row.Count / 2).Bounds;
                    double height = Math.Min(anchor.Height, fragment.Bounds.Height);
                    double overlap = Math.Min(anchor.Bottom, fragment.Bounds.Bottom) - Math.Max(anchor.Top, fragment.Bounds.Top);
                    double distance = Math.Abs(Center(anchor) - Center(fragment.Bounds));
                    if (overlap >= height * 0.5 && distance <= height * 0.6 && distance < bestDistance)
                    {
                        match = row; bestDistance = distance;
                    }
                }
                if (match == null) { match = new List<OcrTextFragment>(); rows.Add(match); }
                match.Add(fragment);
            }
            var result = new StringBuilder();
            foreach (var row in rows.OrderBy(items => items.Select(item => Center(item.Bounds)).OrderBy(value => value).ElementAt(items.Count / 2)))
            {
                if (result.Length > 0) result.Append(Environment.NewLine);
                OcrTextFragment previous = null;
                foreach (var fragment in row.OrderBy(item => item.Bounds.Left))
                {
                    if (previous != null)
                    {
                        double gap = fragment.Bounds.Left - previous.Bounds.Right;
                        result.Append(gap >= Math.Min(previous.Bounds.Height, fragment.Bounds.Height) * 2 ? "\t" : " ");
                    }
                    result.Append(fragment.Text.Trim());
                    previous = fragment;
                }
            }
            return result.ToString();
        }

        private static double Center(Rect bounds) { return bounds.Top + bounds.Height / 2; }
    }
}

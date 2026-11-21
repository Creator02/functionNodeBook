using System;
using System.Collections.Generic;
using System.Linq;

namespace FileManagerTool.Services
{
    public enum TabCloseScope { Current, All, Others, Left, Right }

    public static class TabLayoutService
    {
        public static int VisibleStart(IList<double> widths, double availableWidth, int end)
        {
            if (widths.Count == 0) return 0;
            int start = Math.Max(0, Math.Min(end, widths.Count - 1));
            double used = widths[start];
            while (start > 0 && used + widths[start - 1] <= availableWidth) used += widths[--start];
            return start;
        }

        public static T[] CloseTargets<T>(IList<T> documents, T target, TabCloseScope scope)
        {
            int index = documents.IndexOf(target);
            if (index < 0) return new T[0];
            return documents.Where((document, i) => scope == TabCloseScope.All ||
                scope == TabCloseScope.Current && i == index || scope == TabCloseScope.Others && i != index ||
                scope == TabCloseScope.Left && i < index || scope == TabCloseScope.Right && i > index).ToArray();
        }
    }
}

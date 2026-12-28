using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;

namespace SecondScreen
{
    internal sealed class AppTabDetector
    {
        private static readonly PropertyCondition Strip = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Tab);
        private static readonly PropertyCondition Item = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.TabItem);
        private IntPtr emptyWindow, stripOwner;
        private AutomationElement cachedStrip;
        private readonly Stopwatch emptyAge = new Stopwatch(), stripAge = new Stopwatch();

        // No names, text, URLs or accessibility event subscriptions. Keep the properties
        // in one batch so the cost does not grow by a cross-process call for every tab.
        private static AutomationElementCollection GetItems(AutomationElement root, TreeScope scope)
        {
            var cache = new CacheRequest { AutomationElementMode = AutomationElementMode.None };
            cache.Add(AutomationElement.BoundingRectangleProperty);
            cache.Add(AutomationElement.IsOffscreenProperty);
            using (cache.Activate()) return root.FindAll(scope, Item);
        }

        private AutomationElementCollection ReadTabs(IntPtr window, double top, double scale)
        {
            // Reuse just the container for a short time. Positions and visibility of the
            // individual tabs must always be read anew as tabs open, close or move.
            if (window == stripOwner && cachedStrip != null && stripAge.ElapsedMilliseconds < 4000)
            {
                try
                {
                    var current = GetItems(cachedStrip, TreeScope.Children);
                    if (current.Count != 0) return current;
                }
                catch (ElementNotAvailableException) { }
            }
            cachedStrip = null;
            var root = AutomationElement.FromHandle(window);
            if (root == null) return null;
            // A compact native tab strip is common in Chromium. Searching only its children
            // avoids walking the document tree on every check, even with a large page open.
            var strip = root.FindFirst(TreeScope.Descendants, Strip);
            if (strip != null)
            {
                Rect r = strip.Current.BoundingRectangle;
                if (!r.IsEmpty && r.Height <= 96 * scale && r.Bottom > top && r.Top <= top + 54 * scale)
                {
                    var headers = GetItems(strip, TreeScope.Children);
                    if (headers.Count > 0)
                    {
                        cachedStrip = strip;
                        stripOwner = window;
                        stripAge.Restart();
                        return headers;
                    }
                }
            }
            // Editors, native frameworks and custom providers may nest their tab items.
            return GetItems(root, TreeScope.Descendants);
        }

        internal bool Intersects(IntPtr window, List<Rect> visible, Geometry shape, double left, double top, DpiScale dpi)
        {
            if (emptyWindow == window && emptyAge.ElapsedMilliseconds < 900) return false;
            AutomationElementCollection items;
            try { items = ReadTabs(window, top, dpi.DpiScaleY); }
            catch (ElementNotAvailableException) { cachedStrip = null; return false; }
            catch (InvalidOperationException) { cachedStrip = null; return false; }
            catch (System.Runtime.InteropServices.COMException) { cachedStrip = null; return false; }
            catch (UnauthorizedAccessException) { cachedStrip = null; return false; }
            if (items == null || items.Count == 0)
            {
                emptyWindow = window;
                emptyAge.Restart();
                return false;
            }
            emptyWindow = IntPtr.Zero;
            foreach (AutomationElement item in items)
            {
                if (item.Cached.IsOffscreen) continue;
                var tab = item.Cached.BoundingRectangle;
                if (tab.IsEmpty || tab.Width <= 0 || tab.Height <= 0 || tab.Height > 120 * dpi.DpiScaleY) continue;
                foreach (var part in visible)
                {
                    Rect overlap = Rect.Intersect(tab, part);
                    if (overlap.IsEmpty || overlap.Width < 1 || overlap.Height < 1) continue;
                    var local = new Rect((overlap.X - left) / dpi.DpiScaleX, (overlap.Y - top) / dpi.DpiScaleY,
                        overlap.Width / dpi.DpiScaleX, overlap.Height / dpi.DpiScaleY);
                    if (shape.FillContainsWithDetail(new RectangleGeometry(local)) != IntersectionDetail.Empty) return true;
                }
            }
            return false;
        }
    }
}

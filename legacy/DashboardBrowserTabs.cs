using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace SecondScreen
{
    internal sealed partial class IslandWindow
    {
        private const int ExStyle = -20, Transparent = 0x20;
        private readonly DispatcherTimer tabTimer = new DispatcherTimer(DispatcherPriority.Background);
        private readonly Stopwatch lastCheck = new Stopwatch(), edgeHover = new Stopwatch();
        private bool waitForLeave, passClicks, edgeOpened, draggingIntoEdge;
        private int hoverX;
        private readonly AppTabDetector tabDetector = new AppTabDetector();
        private bool probingTabs;
        private bool pauseTabs;
        private IntPtr previousForeground;
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();

        internal void PauseTabChecks(bool pause)
        {
            pauseTabs = pause;
            if (pause) { tabGeneration++; tabTimer.Stop(); }
            else CheckBrowserTabs();
        }
        private int tabGeneration;

        [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint command);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetStyle(IntPtr window, int index);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern int SetStyle(IntPtr window, int index, int style);
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int result, int size);

        [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
        private static extern int GetFrame(IntPtr window, int attribute, out RectPixels rect, int size);

        // Use only the portions visible beneath the island, including side-by-side windows.
        private static Dictionary<IntPtr, List<Rect>> WindowsUnderIsland(IntPtr anchor, Rect bounds)
        {
            var targets = new Dictionary<IntPtr, List<Rect>>();
            var uncovered = new List<Rect> { bounds };
            IntPtr window = anchor;
            for (int i = 0; i < 256 && uncovered.Count != 0; i++)
            {
                window = GetWindow(window, 2); // GW_HWNDNEXT
                if (window == IntPtr.Zero) break;
                RectPixels r;
                if (!IsWindowVisible(window) || IsIconic(window) || !GetWindowRect(window, out r) ||
                    r.Top >= bounds.Bottom || r.Bottom <= bounds.Top || r.Right <= bounds.Left ||
                    r.Left >= bounds.Right || (GetStyle(window, ExStyle) & Transparent) != 0) continue;
                int cloaked;
                if (DwmGetWindowAttribute(window, 14, out cloaked, sizeof(int)) == 0 && cloaked != 0) continue;
                RectPixels frame;
                if (GetFrame(window, 9, out frame, 16) == 0) r = frame;
                if (r.Right <= r.Left || r.Bottom <= r.Top) continue;
                var visible = new Rect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
                for (int j = uncovered.Count - 1; j >= 0; j--)
                {
                    Rect area = uncovered[j], part = Rect.Intersect(area, visible);
                    if (part.IsEmpty || part.Width <= 0 || part.Height <= 0) continue;
                    List<Rect> parts;
                    if (!targets.TryGetValue(window, out parts)) targets[window] = parts = new List<Rect>();
                    parts.Add(part);
                    uncovered.RemoveAt(j);
                    if (part.Left > area.Left) uncovered.Add(new Rect(area.Left, area.Top, part.Left - area.Left, area.Height));
                    if (part.Right < area.Right) uncovered.Add(new Rect(part.Right, area.Top, area.Right - part.Right, area.Height));
                    if (part.Top > area.Top) uncovered.Add(new Rect(part.Left, area.Top, part.Width, part.Top - area.Top));
                    if (part.Bottom < area.Bottom) uncovered.Add(new Rect(part.Left, part.Bottom, part.Width, area.Bottom - part.Bottom));
                }
            }
            return targets;
        }

        internal void CheckBrowserTabs()
        {
            var island = Content as DynamicIsland;
            if (pauseTabs || releasing || handle == IntPtr.Zero || display == null || island == null) return;
            if (!island.AvoidBrowserTabs || Opacity == 0 || !IsVisible)
            {
                tabGeneration++;
                tabTimer.Stop();
                island.SetBrowserOverlap(false);
                return;
            }
            if (!tabTimer.IsEnabled) { tabTimer.Interval = TimeSpan.FromMilliseconds(220); tabTimer.Start(); }
            if (probingTabs)
            {
                if (lastCheck.ElapsedMilliseconds > 1600) island.SetBrowserOverlap(false);
                return;
            }
            // Always compare against the uncollapsed footprint, never the temporary 3-DIP strip.
            var screen = island.Attached ? display.Bounds : display.WorkingArea;
            var dpi = VisualTreeHelper.GetDpi(this);
            double top = screen.Top + (island.Attached ? 0 : 12 * dpi.DpiScaleY);
            double width = island.NormalWidth, height = island.NormalHeight;
            bool docked = island.Attached;
            int center = screen.Left + screen.Width / 2;
            IntPtr anchor = handle;
            int generation = tabGeneration;
            probingTabs = true;
            lastCheck.Restart();
            // UI Automation providers may block. Run one query at a time on an MTA worker.
            Task.Run(() =>
            {
                bool hit = false;
                try
                {
                    var shape = NotchFrame.Outline(docked, width, height);
                    double left = center - shape.Bounds.Width * dpi.DpiScaleX / 2;
                    var bounds = new Rect(left, top, shape.Bounds.Width * dpi.DpiScaleX, height * dpi.DpiScaleY);
                    foreach (var entry in WindowsUnderIsland(anchor, bounds))
                    {
                        if (tabDetector.Intersects(entry.Key, entry.Value, shape, left, top, dpi)) { hit = true; break; }
                    }
                }
                catch (Exception ex) { Debug.WriteLine("Tab detection: " + ex.GetType().Name); }
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    probingTabs = false;
                    if (releasing || generation != tabGeneration || !island.AvoidBrowserTabs || !IsVisible ||
                        docked != island.Attached || width != island.NormalWidth || height != island.NormalHeight ||
                        lastCheck.ElapsedMilliseconds > 1600) return;
                    island.SetBrowserOverlap(hit);
                }), DispatcherPriority.Background);
            });
        }

        private void SetTabPassThrough(bool pass)
        {
            if (handle == IntPtr.Zero) return;
            int style = GetStyle(handle, ExStyle);
            SetStyle(handle, ExStyle, pass ? style | Transparent : style & ~Transparent);
            passClicks = pass;
            edgeHover.Reset();
            waitForLeave = edgeOpened;
            edgeOpened = false;
        }

        private void MonitorTabs()
        {
            var island = Content as DynamicIsland;
            if (island == null || display == null || !tabTimer.IsEnabled) return;
            var area = island.Attached ? display.Bounds : display.WorkingArea;
            var mouse = Forms.Cursor.Position;
            var dpi = VisualTreeHelper.GetDpi(this);
            // React promptly to a new foreground window or an approaching pointer.
            // Avoid walking another app's accessibility tree continuously while idle.
            IntPtr foreground = GetForegroundWindow();
            bool near = mouse.Y >= area.Top && mouse.Y < area.Top + 115 * dpi.DpiScaleY &&
                mouse.X >= area.Left && mouse.X < area.Right;
            if (!island.IsExpanded && (!lastCheck.IsRunning || foreground != previousForeground ||
                lastCheck.ElapsedMilliseconds >= (near ? 200 : 1800))) CheckBrowserTabs();
            previousForeground = foreground;
            bool atEdge = Math.Abs(mouse.X - (area.Left + area.Width / 2)) <= 47 * dpi.DpiScaleX &&
                mouse.Y >= area.Top && mouse.Y < area.Top + 3 * dpi.DpiScaleY;
            bool nearStrip = Math.Abs(mouse.X - (area.Left + area.Width / 2)) <= 47 * dpi.DpiScaleX &&
                mouse.Y >= area.Top && mouse.Y < area.Top + 12 * dpi.DpiScaleY;
            if (Forms.Control.MouseButtons != Forms.MouseButtons.Left) draggingIntoEdge = false;
            else if (!nearStrip) draggingIntoEdge = true;
            bool dragAtStrip = island.AllowDrop && draggingIntoEdge && nearStrip;
            if (passClicks && (dragAtStrip || ShouldReveal(atEdge, Forms.Control.MouseButtons != Forms.MouseButtons.None, mouse.X)))
            {
                island.Expand();
                edgeOpened = true;
            }
            if (edgeOpened && island.IsExpanded)
            {
                // Changing a layered window's input style does not generate MouseEnter
                // until the pointer moves. Also allow crossing the gap above a floating island.
                if (island.IsMouseOver) edgeOpened = false;
                else if (!atEdge && (mouse.Y > area.Top + 16 * dpi.DpiScaleY ||
                    Math.Abs(mouse.X - (area.Left + area.Width / 2)) > 60 * dpi.DpiScaleX || mouse.Y < area.Top))
                {
                    edgeOpened = false;
                    if (!island.GeminiVisible && !island.IsMouseCaptureWithin) island.Collapse(false);
                }
            }
            var interval = TimeSpan.FromMilliseconds(edgeOpened || (passClicks && near) ? 65 : 220);
            if (tabTimer.Interval != interval) tabTimer.Interval = interval;
        }

        private bool ShouldReveal(bool atEdge, bool dragging, int x)
        {
            if (!atEdge) waitForLeave = false;
            else if (dragging) waitForLeave = true;
            if (waitForLeave || !atEdge) { edgeHover.Reset(); return false; }
            if (!edgeHover.IsRunning || Math.Abs(x - hoverX) > 5)
            {
                hoverX = x;
                edgeHover.Restart();
            }
            return edgeHover.ElapsedMilliseconds >= 450;
        }
    }
}

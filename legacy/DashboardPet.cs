using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace SecondScreen
{
    // Original 18 x 16 sprites. Draw only when the expression changes.
    internal sealed class PixelPet : Image
    {
        internal static readonly string[] Names = { "Không dùng", "Mèo sữa", "Cún Shiba", "Ếch xanh" };
        private static readonly string[][] Shapes = {
            new string[] {
                "....##......##....",
                "....#W#....#W#....",
                "....#PP####PP#....",
                "...#WWWWWWWWWW#...",
                "...#WWWWWWWWWW#...",
                "..#WWWEEWWEEWWW#..",
                "..#WPPEEWWEEPPW#..",
                "..#WWWWWPPWWWWW#..",
                "...#SWWWWWWWWC#...",
                ".##.##SSSSSS##....",
                "#WW#.#WWYYWW#.....",
                "#WS##WWWWWWWS#....",
                ".#WW#WWWWWWWS#....",
                "..#SS#WWSSWW#.....",
                "...###WW##WW#.....",
                "......##..##......" },
            new string[] {
                "....##......##....",
                "...#OO#....#OO#...",
                "...#POO####OOP#...",
                "...#OOOOOOOOOO#...",
                "..#OOWWOOOOWWOO#..",
                "..#OOOOOOOOOOOO#..",
                "..#OOEEOOOOEEOO#..",
                "..#WOEEOWWOEEOW#..",
                "..#WWWW####WWWW#..",
                "...#WWWWPPWWWW#...",
                ".##.##RRRRRR##....",
                "#WO##OOWYYWOO#....",
                "#OOO#OOWWWWOO#....",
                ".###D#OOWWOO#.....",
                "....##WW##WW#.....",
                "......##..##......" },
            new string[] {
                "..................",
                "....###....###....",
                "...#GGG#..#GGG#...",
                "..#GWWWG##GWWWG#..",
                "..#GWEEWGGWEEWG#..",
                "..#GWEEWGGWEEWG#..",
                ".#GGGGGGGGGGGGGG#.",
                ".#GPPG#GGGG#GPPG#.",
                ".#GGGGG####GGGGG#.",
                "..#AGGGGGGGGGGA#..",
                "...##AGGGGGGA##...",
                "..#GG#GLLLLG#GG#..",
                ".#GGA#LLLLLL#AGG#.",
                ".#AAA#GLLLLG#AAA#.",
                "..##GG######GG##..",
                "....##......##...." }
        };
        private static readonly BitmapSource[,] Frames = new BitmapSource[3, 5];
        private readonly DispatcherTimer timer;
        private readonly TranslateTransform offset = new TranslateTransform();
        private readonly ScaleTransform direction = new ScaleTransform();
        private int kind;
        private bool blink;
        internal bool Moving { get; private set; }
        internal event Action Finished;

        internal PixelPet(double size, bool animate)
        {
            Width = size; Height = size * 16 / 18;
            VerticalAlignment = VerticalAlignment.Center;
            SnapsToDevicePixels = true;
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
            if (!animate) return;
            RenderTransformOrigin = new Point(.5, .5);
            RenderTransform = new TransformGroup { Children = { direction, offset } };
            timer = new DispatcherTimer(DispatcherPriority.Background);
            timer.Tick += (s, e) => { blink = !blink; Source = Frame(kind, blink ? 1 : 0);
                timer.Interval = TimeSpan.FromMilliseconds(blink ? 145 : 4100); };
            IsVisibleChanged += (s, e) => UpdateTimer();
        }

        internal void Choose(int value)
        {
            kind = value >= 1 && value < Names.Length ? value : 0;
            Visibility = kind == 0 ? Visibility.Collapsed : Visibility.Visible;
            ToolTip = kind == 0 ? null : Names[kind];
            UpdateTimer();
        }

        private void UpdateTimer()
        {
            blink = false;
            StopMotion();
            Source = kind == 0 ? null : Frame(kind, 0);
            if (timer == null) return;
            timer.Stop();
            if (kind > 0 && IsVisible && SystemParameters.ClientAreaAnimation)
            {
                timer.Interval = TimeSpan.FromMilliseconds(4100);
                timer.Start();
            }
        }

        internal void StopMotion()
        {
            if (!Moving) return;
            Moving = false;
            offset.BeginAnimation(TranslateTransform.XProperty, null);
            offset.BeginAnimation(TranslateTransform.YProperty, null);
            direction.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            BeginAnimation(SourceProperty, null);
            if (IsVisible && kind > 0 && SystemParameters.ClientAreaAnimation)
            {
                timer.Interval = TimeSpan.FromMilliseconds(4100);
                timer.Start();
            }
            if (Finished != null) Finished();
        }

        internal void Jump(double distance, bool eating)
        {
            if (timer == null || !IsVisible || kind == 0 || Moving || !SystemParameters.ClientAreaAnimation) return;
            timer.Stop();
            Moving = true;
            bool run = distance > 10;
            int steps = run ? 24 : 12;
            var frames = new ObjectAnimationUsingKeyFrames();
            var x = new DoubleAnimationUsingKeyFrames();
            var y = new DoubleAnimationUsingKeyFrames();
            var turn = new DoubleAnimationUsingKeyFrames();
            for (int i = 0; i <= steps; i++)
            {
                var time = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(i * 85));
                double t = i / (double)steps;
                double travel = .5 - .5 * Math.Cos(2 * Math.PI * t);
                double hop = Math.Abs(Math.Sin((run ? 6 : 3) * Math.PI * t));
                double lift = eating && i < 6 ? 3 * hop : -(run ? 4 : 5) * hop * hop;
                x.KeyFrames.Add(new LinearDoubleKeyFrame(-distance * travel, time));
                y.KeyFrames.Add(new LinearDoubleKeyFrame(lift, time));
                int pose = i == steps ? 0 : eating && i < 6 ? 1 : hop > .85 ? 4 : 2 + (i / 2) % 2;
                frames.KeyFrames.Add(new DiscreteObjectKeyFrame(Frame(kind, pose), time));
            }
            if (run)
            {
                turn.KeyFrames.Add(new DiscreteDoubleKeyFrame(-1, KeyTime.FromTimeSpan(TimeSpan.Zero)));
                turn.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1020))));
                direction.BeginAnimation(ScaleTransform.ScaleXProperty, turn);
            }
            frames.Completed += (s,e) => UpdateTimer();
            offset.BeginAnimation(TranslateTransform.XProperty, x);
            offset.BeginAnimation(TranslateTransform.YProperty, y);
            BeginAnimation(SourceProperty, frames);
        }

        private static BitmapSource Frame(int kind, int slot)
        {
            bool closed = slot == 1;
            var cached = Frames[kind - 1, slot];
            if (cached != null) return cached;
            var rows = Shapes[kind - 1];
            const string keys = "#WPSCYORDGAL";
            int[] colors = { 0x242439, 0xFFFDF7, 0xFF9CAA, 0xC1CBE1, 0xE5EBFF, 0xFFCF54,
                0xF69B49, 0xE14D59, 0xAB582D, 0x8EDA73, 0x479F62, 0xE7F8A8 };
            var pixels = new int[18 * 16];
            for (int y = 0; y < 16; y++)
                for (int x = 0; x < 18; x++)
                {
                    char c = rows[y][x];
                    if (c == 'E') c = closed && rows[y + 1][x] == 'E' ? (kind == 2 ? 'O' : 'W') : '#';
                    int index = keys.IndexOf(c);
                    if (index < 0) continue;
                    int dx = 0, dy = 0;
                    if (slot >= 2 && y >= 13)
                    {
                        // Alternate paws, then tuck both feet up at the apex.
                        bool left = x < 9;
                        dy = slot == 4 || left == (slot == 2) ? -1 : 0;
                        dx = (left ? -1 : 1) * (slot == 4 ? 1 : slot == 2 ? 1 : -1);
                    }
                    if (kind != 3 && x < 4 && y >= 9 && slot == 3) dy--;
                    if (x + dx >= 0 && x + dx < 18)
                        pixels[(y + dy) * 18 + x + dx] = unchecked((int)0xff000000) | colors[index];
                }
            var image = BitmapSource.Create(18, 16, 96, 96, PixelFormats.Bgra32, null, pixels, 18 * 4);
            image.Freeze();
            Frames[kind - 1, slot] = image;
            return image;
        }
    }
}

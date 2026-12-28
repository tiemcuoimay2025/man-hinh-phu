using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace SecondScreen
{
    internal sealed partial class DynamicIsland
    {
        private readonly Random petRandom = new Random();
        private readonly DispatcherTimer playTimer = new DispatcherTimer(DispatcherPriority.Background);
        private readonly DispatcherTimer petFeedback = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        private readonly TextBlock mealTitle = Ui.Text("", NotchType.Body, Ui.Ink, true);
        private readonly TextBlock mealDetail = Ui.Text("", NotchType.Caption, Ui.Muted);
        private readonly PixelPet mealPet = new PixelPet(31, true);
        private readonly FrameworkElement hungryDot = Ui.Dot(Ui.Orange, 6);
        private Button feedButton;
        private Border mealCard;
        private Action savePet;
        private long lastObservedMeal;
        private bool HasPet { get { return options.NotchEnabled && options.NotchPet > 0 && options.NotchPet < PixelPet.Names.Length; } }

        private void CreatePetCare()
        {
            feedButton = Ui.Button("Cho ăn", FeedPet, Ui.Yellow);
            feedButton.Content = Ui.Horizontal(Ui.Icon("M3,11 H21 Q19,20 12,20 Q5,20 3,11 Z M7,8 Q5,5 8,3 M12,8 Q10,5 13,3 M17,8 Q15,5 18,3", Ui.Yellow, 16),
                Ui.Space(6), Ui.Text("Cho ăn", NotchType.Body, Ui.Yellow, true));
            AutomationProperties.SetName(feedButton, "Cho thú cưng ăn");
            mealCard = Ui.Well(Ui.Row(Ui.Horizontal(mealPet, Ui.Space(10), Ui.Vertical(mealTitle,mealDetail)), feedButton), new Thickness(10,7,9,7));
            mealCard.Visibility = Visibility.Collapsed;
            hungryDot.HorizontalAlignment = HorizontalAlignment.Right;
            hungryDot.VerticalAlignment = VerticalAlignment.Top;
            hungryDot.IsHitTestVisible = false;
            hungryDot.Visibility = Visibility.Collapsed;
            headerPet.Cursor = Cursors.Hand;
            headerPet.MouseLeftButtonUp += (s,e) => { e.Handled = true; FeedPet(); };
            compactPet.Finished += () => compactTime.Opacity = 1;
            playTimer.Tick += (s,e) => { PlayWithPet(); SchedulePet(false); };
            petFeedback.Tick += (s,e) => {
                petFeedback.Stop();
                UpdatePetMeal(DateTime.Now, false);
            };
            IsVisibleChanged += (s,e) => SchedulePet(true);
        }

        private void SchedulePet(bool first)
        {
            playTimer.Stop();
            if (disposed || sessionPaused || !IsVisible || !HasPet || !options.PetMotion || !SystemParameters.ClientAreaAnimation) return;
            playTimer.Interval = TimeSpan.FromSeconds(first ? petRandom.Next(12,22) : petRandom.Next(55,121));
            playTimer.Start();
        }

        private void PlayWithPet()
        {
            if (!HasPet || !options.PetMotion || current != null || rendering || DropActive || notchTools.IsRecording ||
                timerActive || timerPaused || !IsVisible || !SystemParameters.ClientAreaAnimation) return;
            if (opened)
            {
                if (page == IslandPage.Activity && !headerPet.IsMouseOver) headerPet.Jump(0, false);
                return;
            }
            if (SlimIdle || !compactPet.IsVisible || compactPet.Moving || miniBars.IsVisible) return;
            double room = compactPet.TranslatePoint(new Point(),compact).X -
                compactTitle.TranslatePoint(new Point(compactTitle.ActualWidth,0),compact).X - 8;
            if (room < 16) return;
            compactTime.Opacity = 0;
            compactPet.Jump(Math.Min(room, 104), false);
            if (!compactPet.Moving) compactTime.Opacity = 1;
        }

        internal static long MealSlot(DateTime now)
        {
            int hour = now.Hour >= 18 ? 18 : now.Hour >= 12 ? 12 : now.Hour >= 7 ? 7 : 0;
            return hour == 0 ? 0 : now.Date.AddHours(hour).Ticks;
        }

        private static string NextMeal(DateTime now)
        {
            return now.Hour < 7 ? "07:00" : now.Hour < 12 ? "12:00" : now.Hour < 18 ? "18:00" : "07:00 ngày mai";
        }

        private void UpdatePetMeal(DateTime now, bool announce)
        {
            long slot = MealSlot(now);
            bool due = HasPet && options.PetMeals && slot != 0 && slot > options.LastPetMeal;
            bool changed = slot != lastObservedMeal;
            lastObservedMeal = slot;
            string name = HasPet ? PixelPet.Names[options.NotchPet] : "";
            headerPet.ToolTip = compactPet.ToolTip = !options.PetMeals ? name : due ? name + " · Bấm để cho ăn" :
                name + " · Bữa tiếp theo lúc " + NextMeal(now);
            if (!due && petFeedback.IsEnabled && !changed && HasPet && options.PetMeals) return;
            petFeedback.Stop();
            hungryDot.Visibility = Shown(due);
            feedButton.Visibility = Visibility.Visible;
            mealCard.Visibility = Shown(due);
            if (due)
            {
                mealTitle.Text = name + " đến giờ ăn rồi!";
                mealDetail.Text = now.Hour < 12 ? "Bữa sáng  ·  07:00" : now.Hour < 18 ? "Bữa trưa  ·  12:00" : "Bữa tối  ·  18:00";
                if (announce && changed && current == null && !DropActive && !notchTools.IsRecording)
                    Publish("pet-meal", mealTitle.Text, "Mở trang chủ Notch để cho ăn", 0);
            }
            LayoutHome();
            if (opened && page == IslandPage.Activity) Fit();
        }

        private void FeedPet()
        {
            if (!HasPet) return;
            DateTime now = DateTime.Now;
            long slot = MealSlot(now);
            bool hungry = options.PetMeals && slot > options.LastPetMeal && slot != 0;
            if (options.PetMotion) headerPet.Jump(0, hungry);
            if (!options.PetMeals) return;
            if (hungry)
            {
                options.LastPetMeal = slot;
                if (savePet != null) savePet();
                if (current != null && current.Key == "pet-meal") AdvanceNotice();
                queued.RemoveAll(n => n.Key == "pet-meal");
            }
            if (page != IslandPage.Activity) ShowHome();
            hungryDot.Visibility = feedButton.Visibility = Visibility.Collapsed;
            mealTitle.Text = PixelPet.Names[options.NotchPet] + (hungry ? " đã ăn no  ♥" : " chưa đói");
            mealDetail.Text = "Bữa tiếp theo lúc " + NextMeal(now);
            headerPet.ToolTip = compactPet.ToolTip = mealDetail.Text;
            mealCard.Visibility = Visibility.Visible;
            LayoutHome();
            Fit();
            if (options.PetMotion) mealPet.Jump(0, hungry);
            petFeedback.Stop();
            petFeedback.Start();
        }
    }
}

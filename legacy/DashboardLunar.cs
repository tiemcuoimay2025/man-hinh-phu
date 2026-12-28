using System;
using System.Globalization;

namespace SecondScreen
{
    internal static class VietnameseLunarCalendar
    {
        // Vietnamese calendar rules and astronomical constants described by Hồ Ngọc Đức.
        // https://xemamlich.uhm.vn/calrules.html
        private const double VietnamOffsetInDays = 7.0 / 24;
        private const double SynodicMonth = 29.530588853;
        private const double NewMoonEpoch = 2415021.076998695;
        private static readonly string[] Stems = { "Giáp", "Ất", "Bính", "Đinh", "Mậu", "Kỷ", "Canh", "Tân", "Nhâm", "Quý" };
        private static readonly string[] Branches = { "Tý", "Sửu", "Dần", "Mão", "Thìn", "Tỵ", "Ngọ", "Mùi", "Thân", "Dậu", "Tuất", "Hợi" };
        private static readonly DateTime JulianReference = new DateTime(2000, 1, 1);

        public static string Display(DateTime vietnamDate)
        {
            if (vietnamDate.Year < 1976 || vietnamDate.Year > 2099) return "Âm lịch  ·  —";
            int day = JulianDate(vietnamDate);
            int moon = (int)Math.Floor((day - NewMoonEpoch) / SynodicMonth);
            while (NewMoon(moon + 1) <= day) moon++;
            while (NewMoon(moon) > day) moon--;
            int monthStart = NewMoon(moon);

            int year = vietnamDate.Year;
            int firstWinterMonth = WinterMonth(year);
            int nextWinterMonth = firstWinterMonth;
            if (monthStart > firstWinterMonth)
            {
                year++;
                nextWinterMonth = WinterMonth(year);
            }
            else firstWinterMonth = WinterMonth(year - 1);

            int monthsSinceWinter = (monthStart - firstWinterMonth) / 29;
            int lunarMonth = monthsSinceWinter + 11;
            bool leap = false;
            if (nextWinterMonth - firstWinterMonth > 365)
            {
                int leapOffset = LeapMonthOffset(firstWinterMonth);
                if (monthsSinceWinter >= leapOffset) lunarMonth--;
                leap = monthsSinceWinter == leapOffset;
            }
            lunarMonth = (lunarMonth - 1) % 12 + 1;
            if (lunarMonth >= 11 && monthsSinceWinter < 4) year--;
            return string.Format(CultureInfo.InvariantCulture, "Âm lịch  ·  {0:00}/{1:00}{2}  ·  {3} {4}", day - monthStart + 1,
                lunarMonth, leap ? " nhuận" : "", Stems[(year + 6) % 10], Branches[(year + 8) % 12]);
        }

        private static int JulianDate(DateTime day) { return 2451545 + (day.Date - JulianReference).Days; }
        private static double Sin(double degrees) { return Math.Sin(degrees * Math.PI / 180); }

        private static int NewMoon(int index)
        {
            double t = index / 1236.85, t2 = t * t, t3 = t2 * t;
            double mean = 2415020.75933 + 29.53058868 * index + 0.0001178 * t2 - 0.000000155 * t3
                + 0.00033 * Sin(166.56 + 132.87 * t - 0.009173 * t2);
            double sunAnomaly = 359.2242 + 29.10535608 * index - 0.0000333 * t2 - 0.00000347 * t3;
            double moonAnomaly = 306.0253 + 385.81691806 * index + 0.0107306 * t2 + 0.00001236 * t3;
            double latitude = 21.2964 + 390.67050646 * index - 0.0016528 * t2 - 0.00000239 * t3;
            double adjustment = (0.1734 - 0.000393 * t) * Sin(sunAnomaly) + 0.0021 * Sin(2 * sunAnomaly)
                - 0.4068 * Sin(moonAnomaly) + 0.0161 * Sin(2 * moonAnomaly) - 0.0004 * Sin(3 * moonAnomaly)
                + 0.0104 * Sin(2 * latitude) - 0.0051 * Sin(sunAnomaly + moonAnomaly) - 0.0074 * Sin(sunAnomaly - moonAnomaly)
                + 0.0004 * Sin(2 * latitude + sunAnomaly) - 0.0004 * Sin(2 * latitude - sunAnomaly)
                - 0.0006 * Sin(2 * latitude + moonAnomaly) + 0.0010 * Sin(2 * latitude - moonAnomaly)
                + 0.0005 * Sin(2 * moonAnomaly + sunAnomaly);
            double deltaTime = -0.000278 + 0.000265 * t + 0.000262 * t2;
            return (int)Math.Floor(mean + adjustment - deltaTime + 0.5 + VietnamOffsetInDays);
        }

        private static int SolarSector(int julianDay)
        {
            double t = (julianDay - 2451545.5 - VietnamOffsetInDays) / 36525;
            double t2 = t * t;
            double anomaly = 357.52910 + 35999.05030 * t - 0.0001559 * t2 - 0.00000048 * t2 * t;
            double longitude = 280.46645 + 36000.76983 * t + 0.0003032 * t2
                + (1.914600 - 0.004817 * t - 0.000014 * t2) * Sin(anomaly)
                + (0.019993 - 0.000101 * t) * Sin(2 * anomaly) + 0.000290 * Sin(3 * anomaly);
            return (int)Math.Floor((longitude - 360 * Math.Floor(longitude / 360)) / 30);
        }

        private static int WinterMonth(int year)
        {
            int endOfYear = JulianDate(new DateTime(year, 12, 31));
            int index = (int)Math.Floor((endOfYear - 2415021) / SynodicMonth);
            int start = NewMoon(index);
            return SolarSector(start) >= 9 ? NewMoon(index - 1) : start;
        }

        private static int LeapMonthOffset(int winterMonth)
        {
            int index = (int)Math.Floor((winterMonth - NewMoonEpoch) / SynodicMonth + 0.5);
            int previousSector = SolarSector(NewMoon(index + 1));
            for (int month = 2; month < 14; month++)
            {
                int sector = SolarSector(NewMoon(index + month));
                if (sector == previousSector) return month - 1;
                previousSector = sector;
            }
            return 13;
        }
    }
}

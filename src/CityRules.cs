// CITY WORKS LS - pure rules (no GTA reference, unit tested by tests\CityTests.cs).
// Los Santos = Los Angeles: StreetsLA / LADWP / Caltrans road works and their real hours,
// LAMC 41.40 construction hours, modular (shipping-container) housing like "Hope on Alvarado" (2022),
// dead traffic signals = all-way stop (CVC 21800(d)), LADOT temporary stop signs and signal repair crews.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace CityWorks
{
    public enum RoadKind { Street, Avenue, Rural, Highway, Freeway }
    public enum WorkKind { UtilityCut, Resurfacing, WaterMain, Sewer, FreewayNight, WaterBreak }
    public enum Phase { Posted, Grading, Foundation, Modules, Finishing, Done }
    public enum Crossing { StopFirst, Roll, Blow }

    // One road work site, saved between sessions. Times are game minutes (see GameMinute).
    public sealed class Work
    {
        public int Id;
        public WorkKind Kind;
        public float X, Y, Z, Heading;
        public long Start, End;
    }

    // One building plot, saved between sessions. Worked = construction minutes already done.
    public sealed class Plot
    {
        public int Id;
        public float X, Y, Z, Heading;
        public long Worked, LastSeen;
        public int Floors, PerFloor;
    }

    public static class Rules
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // ------------------------------------------------------------------ game time
        // Absolute game minutes from the in-game date (kept in the savegame, so progress follows your save).
        public static long GameMinute(int year, int month, int day, int hour, int minute)
        {
            int y = Clamp(year, 1, 9000), mo = Clamp(month, 1, 12);
            int d = Clamp(day, 1, DateTime.DaysInMonth(y, mo));
            return new DateTime(y, mo, d).Ticks / TimeSpan.TicksPerMinute + Clamp(hour, 0, 23) * 60 + Clamp(minute, 0, 59);
        }

        public static DateTime ToDate(long minute) { return new DateTime(Math.Max(0, minute) * TimeSpan.TicksPerMinute); }

        public const long Day = 1440;

        // ------------------------------------------------------------------ roads (same table as HumanTrafficAI / Road Law LS)
        public static RoadKind Classify(string street)
        {
            if (string.IsNullOrEmpty(street)) return RoadKind.Street;
            string s = " " + street.ToLowerInvariant() + " ";
            if (s.Contains(" fwy ") || s.Contains("freeway")) return RoadKind.Freeway;
            if (s.Contains(" hwy ") || s.Contains("highway") || s.Contains(" route ") || s.Contains("interstate")) return RoadKind.Highway;
            if (s.Contains(" blvd ") || s.Contains("boulevard") || s.Contains(" ave ") || s.Contains("avenue") || s.Contains(" pkwy ") || s.Contains("parkway")) return RoadKind.Avenue;
            if (s.Contains(" rd ") || s.Contains(" road ") || s.Contains(" trail ")) return RoadKind.Rural;
            return RoadKind.Street;
        }

        // ------------------------------------------------------------------ road works
        // Who does what in LA: StreetsLA (utility cuts, resurfacing), LADWP (water mains, breaks),
        // LA Sanitation (sewers), Caltrans (freeways, at night only).
        public static WorkKind PickWork(RoadKind road, double u)
        {
            if (road == RoadKind.Freeway || road == RoadKind.Highway) return WorkKind.FreewayNight;
            if (road == RoadKind.Avenue) return u < .30 ? WorkKind.UtilityCut : u < .65 ? WorkKind.Resurfacing : u < .90 ? WorkKind.WaterMain : WorkKind.Sewer;
            return u < .50 ? WorkKind.UtilityCut : u < .80 ? WorkKind.Resurfacing : u < .95 ? WorkKind.WaterMain : WorkKind.Sewer;
        }

        // Calendar duration in days (work happens inside it, on work days and hours only).
        public static int DurationDays(WorkKind k, double u)
        {
            u = Clamp01(u) * .999;
            switch (k)
            {
                case WorkKind.UtilityCut: return 1 + (int)(u * 2);       // 1-2 days
                case WorkKind.Resurfacing: return 3 + (int)(u * 3);      // 3-5 days
                case WorkKind.WaterMain: return 14 + (int)(u * 15);      // 2-4 weeks
                case WorkKind.Sewer: return 10 + (int)(u * 11);          // 10-20 days
                case WorkKind.FreewayNight: return 1 + (int)(u * 3);     // 1-3 nights
                default: return 1 + (int)(u * 2);                        // water main break: 1-2 days
            }
        }

        // Full closure with a detour (resurfacing, emergencies); otherwise one lane is coned off.
        public static bool FullClosure(WorkKind k) { return k == WorkKind.Resurfacing || k == WorkKind.WaterBreak; }

        // Trench left open between shifts, covered by steel plates and cones: the lane stays closed 24/7.
        public static bool AroundTheClock(WorkKind k) { return k == WorkKind.WaterMain || k == WorkKind.Sewer || k == WorkKind.WaterBreak; }

        // Crews on site. LADOT keeps lane closures on major streets out of the peak hours (9:00-15:30);
        // Caltrans closes freeway lanes Sunday to Friday nights, 22:00-5:00; an emergency crew never stops.
        public static bool WorkingNow(WorkKind k, DayOfWeek d, int hour, int minute)
        {
            int m = hour * 60 + minute;
            if (k == WorkKind.WaterBreak) return true;
            if (k == WorkKind.FreewayNight)
            {
                if (m >= 22 * 60) return d != DayOfWeek.Saturday && d != DayOfWeek.Friday;   // nights starting Sun-Thu
                if (m < 5 * 60) return d != DayOfWeek.Saturday && d != DayOfWeek.Sunday;     // ending Mon-Fri
                return false;
            }
            if (d == DayOfWeek.Saturday || d == DayOfWeek.Sunday) return false;
            return m >= 9 * 60 && m < 15 * 60 + 30;
        }

        // Is the road closed (fully or one lane) at this game minute?
        public static bool Closed(Work w, long now, DayOfWeek d, int hour, int minute)
        {
            if (now < w.Start || now >= w.End) return false;
            return AroundTheClock(w.Kind) || WorkingNow(w.Kind, d, hour, minute);
        }

        // StreetsLA posts temporary "No Parking" signs 72 hours before resurfacing.
        public static bool Posted(Work w, long now) { return w.Kind == WorkKind.Resurfacing && now >= w.Start - 3 * Day && now < w.Start; }

        public static string WorkLabel(WorkKind k)
        {
            switch (k)
            {
                case WorkKind.UtilityCut: return "StreetsLA - pavement repair";
                case WorkKind.Resurfacing: return "StreetsLA - resurfacing (street closed)";
                case WorkKind.WaterMain: return "LADWP - water main replacement";
                case WorkKind.Sewer: return "LA Sanitation - sewers";
                case WorkKind.FreewayNight: return "Caltrans - night lane closure";
                default: return "LADWP - water main break (emergency)";
            }
        }

        // Poisson event over one check interval, rates per game day.
        public static bool Roll(double perDay, double intervalMinutes, double u) { return u < perDay * intervalMinutes / Day; }

        // ------------------------------------------------------------------ construction (LAMC 41.40 hours)
        // Crews work Mon-Fri 7:00-16:00 and Saturday 8:00-17:00; never on Sunday.
        public static bool BuildingNow(DayOfWeek d, int hour)
        {
            if (d == DayOfWeek.Sunday) return false;
            if (d == DayOfWeek.Saturday) return hour >= 8 && hour < 17;
            return hour >= 7 && hour < 16;
        }

        // Construction minutes between two game minutes (only work hours count).
        public static long WorkMinutesBetween(long from, long to)
        {
            if (to <= from) return 0;
            long total = 0, t = from;
            int guard = 0;
            while (t < to && guard++ < 4000)
            {
                DateTime dt = ToDate(t);
                long dayStart = t - (dt.Hour * 60 + dt.Minute);
                if (dt.DayOfWeek != DayOfWeek.Sunday)
                {
                    long open = dayStart + (dt.DayOfWeek == DayOfWeek.Saturday ? 8 : 7) * 60, close = open + 9 * 60;
                    long a = Math.Max(t, open), b = Math.Min(to, close);
                    if (b > a) total += b - a;
                }
                t = dayStart + Day;
            }
            return total;
        }

        // Phase lengths in WORK days (9 h each): permits + fence, grading, foundation pad, crane setting
        // the modules, stairs / cladding / utilities. A 2-3 storey modular block in about 4 calendar weeks.
        public static readonly int[] PhaseDays = { 3, 3, 4, 5, 4 };

        private static long PhaseLen(int i, float scale) { return Math.Max(1, (long)(PhaseDays[i] * 540 * scale)); }

        public static Phase PhaseOf(long worked, float scale)
        {
            long acc = 0;
            for (int i = 0; i < PhaseDays.Length; i++)
            {
                acc += PhaseLen(i, scale);
                if (worked < acc) return (Phase)i;
            }
            return Phase.Done;
        }

        // 0..1 inside the current phase.
        public static float PhaseProgress(long worked, float scale)
        {
            long acc = 0;
            for (int i = 0; i < PhaseDays.Length; i++)
            {
                long len = PhaseLen(i, scale);
                if (worked < acc + len) return (float)(worked - acc) / len;
                acc += len;
            }
            return 1f;
        }

        public static long PhaseStart(Phase p, float scale)
        {
            long acc = 0;
            for (int i = 0; i < (int)p && i < PhaseDays.Length; i++) acc += PhaseLen(i, scale);
            return acc;
        }

        public static string PhaseLabel(Phase p)
        {
            switch (p)
            {
                case Phase.Posted: return "permit posted, fence";
                case Phase.Grading: return "grading";
                case Phase.Foundation: return "foundation slab";
                case Phase.Modules: return "modules set by crane";
                case Phase.Finishing: return "stairs, facades, hookups";
                default: return "delivered, occupied";
            }
        }

        // Shipping-container modules side by side across the plot, floors stacked, in setting order.
        // Returns local offsets (x across, y along, z up) of each module centre.
        public static List<float[]> ModuleLayout(float len, float wid, float hgt, int floors, int perFloor, float gap)
        {
            List<float[]> list = new List<float[]>();
            for (int f = 0; f < floors; f++)
                for (int i = 0; i < perFloor; i++)
                    list.Add(new[] { (i - (perFloor - 1) * .5f) * (wid + gap), 0f, f * (hgt + .05f) + hgt * .5f });
            return list;
        }

        public static int ModulesPlaced(Phase p, float progress, int total)
        {
            if (p < Phase.Modules) return 0;
            if (p > Phase.Modules) return total;
            return Math.Min(total, (int)Math.Ceiling(Clamp01(progress) * total));
        }

        // A vacant lot: every probe hit bare ground (no building, prop or road), height spread small, no water.
        public static bool LotOk(float[] heights, bool[] blocked, bool[] onRoad, bool water, float tolerance)
        {
            if (heights == null || blocked == null || onRoad == null || heights.Length < 5 || water) return false;
            if (blocked.Length != heights.Length || onRoad.Length != heights.Length) return false;
            float lo = float.MaxValue, hi = float.MinValue;
            for (int i = 0; i < heights.Length; i++)
            {
                if (blocked[i] || onRoad[i] || float.IsNaN(heights[i])) return false;
                lo = Math.Min(lo, heights[i]); hi = Math.Max(hi, heights[i]);
            }
            return hi - lo <= tolerance;
        }

        // Neighbourhoods where LA is actually building (no beach houses, no hills, no desert).
        private static readonly HashSet<string> BuildZones = new HashSet<string>
        {
            "DOWNT", "DTVINE", "SKID", "TEXTI", "LMESA", "STRAW", "DAVIS", "RANCHO", "CHAMH", "KOREAT", "ALTA", "HAWICK",
            "EAST_V", "MIRR", "CYPRE", "ELYSIAN", "MURRI", "BURTON", "VESP", "DELPE", "LEGSQU", "PBOX", "BANNING"
        };

        public static bool BuildZone(string zone) { return zone != null && BuildZones.Contains(zone); }

        // Vacant-lot ground (GTA MaterialHash names): dirt, soil, gravel, sand, clay, mud, dry grass.
        // Pavement, concrete, tarmac and rock are streets, plazas, parking structures or hills.
        public static bool VacantGround(string material)
        {
            if (string.IsNullOrEmpty(material)) return false;
            string m = material.ToLowerInvariant();
            if (m.Contains("underwater") || m.Contains("train") || m.Contains("deep")) return false;
            return m.Contains("dirt") || m.Contains("soil") || m.Contains("gravel") || m.Contains("sand") || m.Contains("clay") || m.Contains("mud") || m.Contains("grass");
        }

        // ------------------------------------------------------------------ dead traffic signals
        // Thunderstorms (lightning, water in controller cabinets) knock signals out; heavy rain sometimes.
        public static double FailPerMinute(bool thunder, bool rain, bool hurricane)
        {
            if (hurricane) return .05;
            if (thunder) return .02;
            return rain ? .004 : 0;
        }

        // Dark signal = all-way stop (CVC 21800(d)); many drivers do not treat it that way.
        // With LADOT's temporary stop signs most of them do.
        public static Crossing CrossingOf(double u, bool stopSigns)
        {
            if (stopSigns) return u < .85 ? Crossing.StopFirst : u < .97 ? Crossing.Roll : Crossing.Blow;
            return u < .50 ? Crossing.StopFirst : u < .82 ? Crossing.Roll : Crossing.Blow;
        }

        public static float StopWaitSeconds(double u) { return 1f + (float)(Clamp01(u) * 2.5); }

        // A dark signal is a low-priority call; a crash there makes it a priority one.
        public static int PoliceEtaMinutes(bool crash, double u)
        {
            return crash ? 6 + (int)(Clamp01(u) * 8) : 20 + (int)(Clamp01(u) * 25);
        }

        public static int StopSignsAfterMinutes(double u) { return 40 + (int)(Clamp01(u) * 30); }
        public static int RepairCrewAfterMinutes(double u) { return 60 + (int)(Clamp01(u) * 90); }
        public static int RepairMinutes(double u) { return 45 + (int)(Clamp01(u) * 135); }

        // Officer in the box: each direction gets its turn.
        public const int PhaseSeconds = 25;

        public static bool AxisGo(int axis, int nowMs, int sinceMs) { return ((Math.Max(0, nowMs - sinceMs) / (PhaseSeconds * 1000)) % 2) == axis; }

        // Which axis a car belongs to, from its heading and the junction's reference heading.
        public static int AxisOf(float heading, float reference)
        {
            float d = Math.Abs(Wrap180(heading - reference));
            return d < 45f || d > 135f ? 0 : 1;
        }

        public static float Wrap180(float a)
        {
            a %= 360f;
            if (a > 180f) a -= 360f;
            if (a <= -180f) a += 360f;
            return a;
        }

        // ------------------------------------------------------------------ save file
        // W|id|kind|x|y|z|h|start|end    P|id|x|y|z|h|worked|lastSeen|floors|perFloor
        public static string Serialize(List<Work> works, List<Plot> plots)
        {
            StringBuilder b = new StringBuilder("# City Works LS - city state (do not edit by hand)\n");
            foreach (Work w in works)
                b.Append("W|").Append(w.Id).Append('|').Append((int)w.Kind).Append('|').Append(F(w.X)).Append('|').Append(F(w.Y)).Append('|').Append(F(w.Z))
                 .Append('|').Append(F(w.Heading)).Append('|').Append(w.Start.ToString(Inv)).Append('|').Append(w.End.ToString(Inv)).Append('\n');
            foreach (Plot p in plots)
                b.Append("P|").Append(p.Id).Append('|').Append(F(p.X)).Append('|').Append(F(p.Y)).Append('|').Append(F(p.Z)).Append('|').Append(F(p.Heading))
                 .Append('|').Append(p.Worked.ToString(Inv)).Append('|').Append(p.LastSeen.ToString(Inv)).Append('|').Append(p.Floors).Append('|').Append(p.PerFloor).Append('\n');
            return b.ToString();
        }

        public static void Parse(string text, List<Work> works, List<Plot> plots)
        {
            if (text == null) return;
            foreach (string raw in text.Split('\n'))
            {
                string[] f = raw.TrimEnd('\r').Split('|');
                try
                {
                    if (f[0] == "W" && f.Length >= 9)
                        works.Add(new Work { Id = I(f[1]), Kind = (WorkKind)Clamp(I(f[2]), 0, 5), X = P(f[3]), Y = P(f[4]), Z = P(f[5]), Heading = P(f[6]), Start = L(f[7]), End = L(f[8]) });
                    else if (f[0] == "P" && f.Length >= 10)
                        plots.Add(new Plot { Id = I(f[1]), X = P(f[2]), Y = P(f[3]), Z = P(f[4]), Heading = P(f[5]), Worked = L(f[6]), LastSeen = L(f[7]), Floors = Clamp(I(f[8]), 1, 4), PerFloor = Clamp(I(f[9]), 2, 8) });
                }
                catch (FormatException) { }
                catch (OverflowException) { }
            }
        }

        private static string F(float v) { return v.ToString("0.###", Inv); }
        private static float P(string s) { return float.Parse(s, NumberStyles.Float, Inv); }
        private static int I(string s) { return int.Parse(s, NumberStyles.Integer, Inv); }
        private static long L(string s) { return long.Parse(s, NumberStyles.Integer, Inv); }

        // ------------------------------------------------------------------ helpers
        public static int Clamp(int v, int lo, int hi) { return v < lo ? lo : v > hi ? hi : v; }
        public static float Clamp(float v, float lo, float hi) { return v < lo ? lo : v > hi ? hi : v; }
        public static double Clamp01(double v) { return v < 0 ? 0 : v > 1 ? 1 : v; }
    }
}

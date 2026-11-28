using System;
using System.Collections.Generic;
using CityWorks;

// Console tests of the pure rules (no game needed). Exit code 1 if any check fails.
public static class CityTests
{
    private static int pass, fail;

    private static void Check(bool ok, string what)
    {
        if (ok) pass++; else { fail++; Console.WriteLine("FAIL " + what); }
    }

    public static int Main()
    {
        Time(); Works(); Hours(); Build(); Lots(); Signals(); Save();
        Console.WriteLine("TESTS " + pass + " ok, " + fail + " failed");
        return fail == 0 ? 0 : 1;
    }

    private static long M(int y, int mo, int d, int h, int mi) { return Rules.GameMinute(y, mo, d, h, mi); }

    private static void Time()
    {
        Check(M(2026, 11, 16, 0, 0) - M(2026, 11, 15, 0, 0) == Rules.Day, "one day = 1440 minutes");
        Check(Rules.ToDate(M(2026, 11, 15, 13, 45)).Hour == 13 && Rules.ToDate(M(2026, 11, 15, 13, 45)).Minute == 45, "date round trip");
        Check(M(2026, 2, 31, 0, 0) == M(2026, 2, 28, 0, 0), "31 February clamps to 28");
        Check(M(2026, 13, 1, 25, 70) == M(2026, 12, 1, 23, 59), "out-of-range values clamped");
        Check(Rules.ToDate(M(2026, 11, 16, 8, 0)).DayOfWeek == DayOfWeek.Monday, "16/11/2026 is a Monday");
    }

    private static void Works()
    {
        Check(Rules.PickWork(RoadKind.Freeway, .5) == WorkKind.FreewayNight && Rules.PickWork(RoadKind.Highway, .1) == WorkKind.FreewayNight, "freeway = Caltrans at night");
        Check(Rules.PickWork(RoadKind.Avenue, .1) == WorkKind.UtilityCut && Rules.PickWork(RoadKind.Avenue, .5) == WorkKind.Resurfacing, "avenue: repair then resurfacing");
        Check(Rules.PickWork(RoadKind.Street, .99) == WorkKind.Sewer, "street: sewers are rare");
        Check(Rules.DurationDays(WorkKind.UtilityCut, 0) == 1 && Rules.DurationDays(WorkKind.UtilityCut, 1) == 2, "repair 1-2 days");
        Check(Rules.DurationDays(WorkKind.WaterMain, 0) == 14 && Rules.DurationDays(WorkKind.WaterMain, 1) == 28, "water main 2-4 weeks");
        Check(Rules.DurationDays(WorkKind.Resurfacing, 2) == 5, "out-of-range u is clamped");
        Check(Rules.FullClosure(WorkKind.Resurfacing) && Rules.FullClosure(WorkKind.WaterBreak) && !Rules.FullClosure(WorkKind.UtilityCut), "street closed only for resurfacing and emergency");
        Check(Rules.AroundTheClock(WorkKind.WaterMain) && !Rules.AroundTheClock(WorkKind.Resurfacing), "trench covered 24/7");
        Work w = new Work { Kind = WorkKind.Resurfacing, Start = M(2026, 11, 16, 0, 0), End = M(2026, 11, 19, 0, 0) };
        Check(Rules.Posted(w, w.Start - Rules.Day) && !Rules.Posted(w, w.Start - 4 * Rules.Day) && !Rules.Posted(w, w.Start), "posted 72 h ahead");
        Check(Rules.Closed(w, M(2026, 11, 16, 10, 0), DayOfWeek.Monday, 10, 0), "resurfacing: closed Monday 10:00");
        Check(!Rules.Closed(w, M(2026, 11, 16, 20, 0), DayOfWeek.Monday, 20, 0), "resurfacing: reopened in the evening");
        Check(!Rules.Closed(w, M(2026, 11, 19, 10, 0), DayOfWeek.Thursday, 10, 0), "end of work site");
        Work m = new Work { Kind = WorkKind.WaterMain, Start = 0, End = 100000 };
        Check(Rules.Closed(m, 500, DayOfWeek.Sunday, 3, 0), "water main: lane closed Sunday 03:00");
        Check(Rules.Roll(1440, 1, .5) && !Rules.Roll(0, 1, 0), "per-minute roll");
    }

    private static void Hours()
    {
        Check(Rules.WorkingNow(WorkKind.UtilityCut, DayOfWeek.Tuesday, 10, 0), "crew on weekdays 10:00");
        Check(!Rules.WorkingNow(WorkKind.UtilityCut, DayOfWeek.Tuesday, 8, 0), "not at rush hour 8:00");
        Check(!Rules.WorkingNow(WorkKind.UtilityCut, DayOfWeek.Tuesday, 16, 0), "not at rush hour 16:00");
        Check(!Rules.WorkingNow(WorkKind.Resurfacing, DayOfWeek.Saturday, 11, 0), "not on the weekend");
        Check(Rules.WorkingNow(WorkKind.FreewayNight, DayOfWeek.Sunday, 23, 0) && Rules.WorkingNow(WorkKind.FreewayNight, DayOfWeek.Monday, 3, 0), "Caltrans Sunday night -> Monday");
        Check(!Rules.WorkingNow(WorkKind.FreewayNight, DayOfWeek.Friday, 23, 0) && !Rules.WorkingNow(WorkKind.FreewayNight, DayOfWeek.Saturday, 2, 0), "Caltrans not Friday night");
        Check(!Rules.WorkingNow(WorkKind.FreewayNight, DayOfWeek.Wednesday, 12, 0), "Caltrans not in daytime");
        Check(Rules.WorkingNow(WorkKind.WaterBreak, DayOfWeek.Sunday, 4, 0), "emergency never stops");
        Check(Rules.BuildingNow(DayOfWeek.Monday, 7) && !Rules.BuildingNow(DayOfWeek.Monday, 16) && !Rules.BuildingNow(DayOfWeek.Sunday, 10), "LAMC 41.40 hours");
        Check(Rules.BuildingNow(DayOfWeek.Saturday, 8) && !Rules.BuildingNow(DayOfWeek.Saturday, 7), "Saturday 8:00-17:00");
    }

    private static void Build()
    {
        long mon = M(2026, 11, 16, 0, 0);
        Check(Rules.WorkMinutesBetween(mon, mon + Rules.Day) == 540, "one Monday = 9 h of work");
        Check(Rules.WorkMinutesBetween(mon, mon + 7 * Rules.Day) == 6 * 540, "one week = 6 days of 9 h");
        Check(Rules.WorkMinutesBetween(mon + 6 * Rules.Day, mon + 7 * Rules.Day) == 0, "Sunday = nothing");
        Check(Rules.WorkMinutesBetween(mon + 8 * 60, mon + 10 * 60) == 120, "Monday 8:00-10:00 = 2 h");
        Check(Rules.WorkMinutesBetween(mon, mon) == 0 && Rules.WorkMinutesBetween(mon + 10, mon) == 0, "empty interval");
        Check(Rules.PhaseOf(0, 1f) == Phase.Posted, "start = permit");
        Check(Rules.PhaseOf(3 * 540, 1f) == Phase.Grading, "after 3 days = grading");
        Check(Rules.PhaseOf(19 * 540, 1f) == Phase.Done, "19 work days = delivered");
        Check(Rules.PhaseOf(19 * 540 - 1, 1f) == Phase.Finishing, "just before = finishing");
        Check(Rules.PhaseOf(10 * 540, .5f) == Phase.Done, "scale 0.5 twice as fast");
        Check(Math.Abs(Rules.PhaseProgress(3 * 540 + 810, 1f) - .5f) < .001f, "half of the grading");
        Check(Rules.PhaseStart(Phase.Modules, 1f) == 10 * 540, "modules after 10 days");
        List<float[]> l = Rules.ModuleLayout(12f, 2.4f, 2.6f, 3, 4, .3f);
        Check(l.Count == 12, "3 floors x 4 modules");
        Check(Math.Abs(l[0][0] + l[3][0]) < .001f, "row centered");
        Check(Math.Abs(l[4][2] - l[0][2] - 2.65f) < .001f, "next floor 2.65 m higher");
        Check(Rules.ModulesPlaced(Phase.Foundation, 1f, 12) == 0 && Rules.ModulesPlaced(Phase.Modules, .5f, 12) == 6 && Rules.ModulesPlaced(Phase.Done, 0f, 12) == 12, "modules set as the crane goes");
        Check(Rules.PhaseLabel(Phase.Done).Length > 0, "libelle");
    }

    private static void Lots()
    {
        float[] h = { 10f, 10.2f, 10.1f, 10.3f, 10f, 10.1f, 10.2f, 10f, 10.1f };
        bool[] no = new bool[9], yes = new bool[9];
        yes[4] = true;
        Check(Rules.LotOk(h, no, no, false, .6f), "flat and empty lot");
        Check(!Rules.LotOk(h, yes, no, false, .6f), "an obstacle = rejected");
        Check(!Rules.LotOk(h, no, yes, false, .6f), "on the road = rejected");
        Check(!Rules.LotOk(h, no, no, true, .6f), "water = rejected");
        float[] slope = { 10f, 10f, 10f, 10f, 11f, 10f, 10f, 10f, 10f };
        Check(!Rules.LotOk(slope, no, no, false, .6f), "slope = rejected");
        Check(!Rules.LotOk(null, no, no, false, .6f) && !Rules.LotOk(new float[3], new bool[3], new bool[3], false, 1f), "too few probes");
        Check(Rules.BuildZone("DAVIS") && !Rules.BuildZone("ROCKF") && !Rules.BuildZone(null), "build zones");
        Check(Rules.VacantGround("DirtTrack") && Rules.VacantGround("Soil") && Rules.VacantGround("GravelSmall") && Rules.VacantGround("GrassShort"), "vacant lot: dirt, gravel, grass");
        Check(!Rules.VacantGround("Tarmac") && !Rules.VacantGround("ConcretePavement") && !Rules.VacantGround("Rock") && !Rules.VacantGround(null), "not on tarmac, sidewalk, rock");
        Check(!Rules.VacantGround("SandUnderwater") && !Rules.VacantGround("GravelTrainTrack") && !Rules.VacantGround("MudDeep"), "not underwater, rail track or bog");
    }

    private static void Signals()
    {
        Check(Rules.FailPerMinute(false, true, true) > Rules.FailPerMinute(true, false, false) && Rules.FailPerMinute(true, false, false) > Rules.FailPerMinute(false, true, false), "hurricane > thunderstorm > rain");
        Check(Rules.FailPerMinute(false, false, false) == 0, "fair weather: never");
        int stop = 0, blow = 0, stopS = 0;
        Random r = new Random(1);
        for (int i = 0; i < 10000; i++)
        {
            Crossing c = Rules.CrossingOf(r.NextDouble(), false);
            if (c == Crossing.StopFirst) stop++;
            if (c == Crossing.Blow) blow++;
            if (Rules.CrossingOf(r.NextDouble(), true) == Crossing.StopFirst) stopS++;
        }
        Check(stop > 4500 && stop < 5500 && blow > 1500 && blow < 2100, "dead signal: only half stop");
        Check(stopS > 8200, "with STOP signs: 85 % stop");
        Check(Rules.PoliceEtaMinutes(true, 1) < Rules.PoliceEtaMinutes(false, 0), "crash = police sooner");
        Check(Rules.StopWaitSeconds(0) == 1f && Rules.StopWaitSeconds(5) == 3.5f, "stop wait is bounded");
        Check(Rules.RepairMinutes(-1) == 45 && Rules.RepairCrewAfterMinutes(1) == 150 && Rules.StopSignsAfterMinutes(0) == 40, "LADOT delays");
        Check(Rules.AxisGo(0, 1000, 0) && !Rules.AxisGo(1, 1000, 0) && Rules.AxisGo(1, 26000, 0), "officer alternates every 25 s");
        Check(Rules.AxisOf(10f, 0f) == 0 && Rules.AxisOf(190f, 0f) == 0 && Rules.AxisOf(90f, 0f) == 1 && Rules.AxisOf(-80f, 0f) == 1, "intersection axes");
        Check(Rules.Wrap180(370f) == 10f && Rules.Wrap180(-190f) == 170f, "angles");
    }

    private static void Save()
    {
        List<Work> w = new List<Work> { new Work { Id = 3, Kind = WorkKind.WaterMain, X = 1.5f, Y = -2.25f, Z = 30f, Heading = 90f, Start = 1000, End = 5000 } };
        List<Plot> p = new List<Plot> { new Plot { Id = 7, X = -10f, Y = 20f, Z = 5f, Heading = 45f, Worked = 1234, LastSeen = 999, Floors = 3, PerFloor = 4 } };
        List<Work> w2 = new List<Work>(); List<Plot> p2 = new List<Plot>();
        Rules.Parse(Rules.Serialize(w, p), w2, p2);
        Check(w2.Count == 1 && w2[0].Kind == WorkKind.WaterMain && w2[0].Y == -2.25f && w2[0].End == 5000, "work site reloaded");
        Check(p2.Count == 1 && p2[0].Worked == 1234 && p2[0].Floors == 3 && p2[0].PerFloor == 4 && p2[0].Heading == 45f, "lot reloaded");
        List<Work> w3 = new List<Work>(); List<Plot> p3 = new List<Plot>();
        Rules.Parse("W|x|y\nP|1|a|b|c|d|e|f|g|h\n#\n\nW|1|2|3", w3, p3);
        Rules.Parse(null, w3, p3);
        Check(w3.Count == 0 && p3.Count == 0, "damaged lines ignored");
    }
}

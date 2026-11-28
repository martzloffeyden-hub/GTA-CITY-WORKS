using System;
using System.Collections.Generic;
using GTA;
using GTA.Math;
using GTA.Native;

namespace CityWorks
{
    // Road works: StreetsLA utility cuts and resurfacing, LADWP water mains and breaks, sewers, Caltrans night closures.
    // Full closures switch the road graph off (NPC traffic takes a real detour); lane closures are coned tapers
    // with a flagger and a work-zone speed limit. Crews only show up in their real working hours.
    public sealed partial class CityScript
    {
        private sealed class SiteRt
        {
            public readonly List<Entity> Ents = new List<Entity>();
            public string State = "";
            public bool RoadOff, Told;
            public int SpeedZone = -1;
        }

        private readonly Dictionary<int, SiteRt> siteRt = new Dictionary<int, SiteRt>();
        private readonly OutputArgument outPos = new OutputArgument(), outHead = new OutputArgument(), outDen = new OutputArgument(), outFlags = new OutputArgument();

        private SiteRt Rt(Work w)
        {
            SiteRt r;
            if (!siteRt.TryGetValue(w.Id, out r)) { r = new SiteRt(); siteRt[w.Id] = r; }
            return r;
        }

        private static Vector3 Pos(Work w) { return new Vector3(w.X, w.Y, w.Z); }

        private void WorksTick(Ped me, long minute, long elapsed)
        {
            if (elapsed > 0)
            {
                if (works.Count < maxWorks && Rules.Roll(worksPerDay, elapsed, rng.NextDouble())) PlanWork(me, minute, false, false);
                if (works.Count < maxWorks && Rules.Roll(breaksPerDay, elapsed, rng.NextDouble())) PlanWork(me, minute, true, false);
            }
            DateTime d = Rules.ToDate(minute);
            for (int i = works.Count - 1; i >= 0; i--)
            {
                Work w = works[i];
                SiteRt r = Rt(w);
                if (minute >= w.End)
                {
                    EndSite(w, r);
                    works.RemoveAt(i);
                    siteRt.Remove(w.Id);
                    dirty = true;
                    Log("WORK_DONE " + w.Kind + " #" + w.Id);
                    continue;
                }
                bool closed = Rules.Closed(w, minute, d.DayOfWeek, d.Hour, d.Minute);
                bool working = closed && Rules.WorkingNow(w.Kind, d.DayOfWeek, d.Hour, d.Minute);
                bool full = Rules.FullClosure(w.Kind) && closed;
                if (full && !r.RoadOff) RoadsOff(w, r);
                else if (!full && r.RoadOff) RoadsOn(w, r);

                string state = Rules.Posted(w, minute) ? "P" : closed ? (working ? "W" : "C") : "";
                float dist = Flat(me.Position, Pos(w));
                if (state.Length == 0 || dist > 320f) { if (r.State.Length > 0) Unload(r); continue; }
                if (dist > 230f) continue;
                if (r.State != state) { Unload(r); Build(w, r, state); }
                if (!r.Told && dist < 180f)
                {
                    r.Told = true;
                    Tell("~o~Road work~s~: " + Rules.WorkLabel(w.Kind) + " - " + World.GetStreetName(Pos(w)) + (state == "P" ? " (no parking from " + When(w.Start) + ")" : " (until " + When(w.End) + ")"));
                }
            }
        }

        // ------------------------------------------------------------------ planning
        private bool Junction(Vector3 p)
        {
            if (!Function.Call<bool>(Hash.GET_VEHICLE_NODE_PROPERTIES, p.X, p.Y, p.Z, outDen, outFlags)) return false;
            return (outFlags.GetResult<int>() & 128) != 0;
        }

        private bool PlanWork(Ped me, long minute, bool emergency, bool demo)
        {
            for (int tries = 0; tries < 8; tries++)
            {
                Vector3 q;
                if (demo) q = me.Position + me.ForwardVector * (35f + tries * 10f);
                else
                {
                    double a = rng.NextDouble() * Math.PI * 2, dd = 300 + rng.NextDouble() * 700;
                    q = me.Position + new Vector3((float)(Math.Cos(a) * dd), (float)(Math.Sin(a) * dd), 0f);
                }
                if (!Function.Call<bool>(Hash.GET_CLOSEST_VEHICLE_NODE_WITH_HEADING, q.X, q.Y, q.Z, outPos, outHead, 1, 3f, 0)) continue;
                Vector3 n = outPos.GetResult<Vector3>();
                float h = outHead.GetResult<float>();
                Vector3 f = Fwd(h);
                if (Junction(n) || Junction(n + f * 25f) || Junction(n - f * 25f)) continue;   // mid-block only
                bool near = false;
                foreach (Work o in works) if (Flat(Pos(o), n) < 150f) near = true;
                foreach (Plot o in plots) if (Flat(new Vector3(o.X, o.Y, o.Z), n) < 60f) near = true;
                if (near) continue;
                RoadKind road = Rules.Classify(World.GetStreetName(n));
                bool freeway = road == RoadKind.Freeway || road == RoadKind.Highway;
                if (emergency && freeway) continue;   // water mains run under city streets
                WorkKind kind = emergency ? WorkKind.WaterBreak : Rules.PickWork(road, rng.NextDouble());
                long dayStart = minute - minute % Rules.Day;
                long start = emergency || demo ? minute : kind == WorkKind.Resurfacing ? dayStart + 3 * Rules.Day : dayStart + (1 + rng.Next(3)) * Rules.Day;
                Work w = new Work { Id = nextId++, Kind = kind, X = n.X, Y = n.Y, Z = n.Z, Heading = h, Start = start, End = start + Rules.DurationDays(kind, rng.NextDouble()) * Rules.Day };
                if (demo)
                {
                    DateTime d = Rules.ToDate(minute);
                    if (!Rules.Closed(w, minute, d.DayOfWeek, d.Hour, d.Minute)) { w.Kind = freeway ? WorkKind.FreewayNight : WorkKind.WaterBreak; w.End = minute + Rules.Day; }
                    if (!Rules.Closed(w, minute, d.DayOfWeek, d.Hour, d.Minute)) w.Kind = WorkKind.WaterMain;
                }
                works.Add(w);
                dirty = true;
                Log("WORK_PLANNED " + w.Kind + " #" + w.Id + " " + World.GetStreetName(n) + " " + When(w.Start) + " -> " + When(w.End));
                return true;
            }
            return false;
        }

        private void DemoWork(Ped me, long minute)
        {
            bool ok = works.Count < 30 && PlanWork(me, minute, false, true);
            GTA.UI.Notification.PostTicker(ok ? "~o~City Works~s~: work site opened in front of you." : "~o~City Works~s~: no straight street segment in front of you.", false, false);
        }

        // ------------------------------------------------------------------ detours
        // Switching the nodes off makes GTA route NPC traffic around the block, like a real detour.
        private static void RoadsOff(Work w, SiteRt r)
        {
            Function.Call(Hash.SET_ROADS_IN_AREA, w.X - 16f, w.Y - 16f, w.Z - 6f, w.X + 16f, w.Y + 16f, w.Z + 6f, false, false);
            r.RoadOff = true;
            Log("ROAD_CLOSED #" + w.Id);
        }

        private static void RoadsOn(Work w, SiteRt r)
        {
            Function.Call(Hash.SET_ROADS_BACK_TO_ORIGINAL, w.X - 16f, w.Y - 16f, w.Z - 6f, w.X + 16f, w.Y + 16f, w.Z + 6f, true);
            r.RoadOff = false;
            Log("ROAD_REOPENED #" + w.Id);
        }

        private static void Unload(SiteRt r)
        {
            Drop(r.Ents);
            if (r.SpeedZone >= 0) { Function.Call<bool>(Hash.REMOVE_ROAD_NODE_SPEED_ZONE, r.SpeedZone); r.SpeedZone = -1; }
            r.State = "";
        }

        private void EndSite(Work w, SiteRt r)
        {
            Unload(r);
            if (r.RoadOff) RoadsOn(w, r);
        }

        private void UnloadWorks(bool reopen)
        {
            foreach (Work w in works)
            {
                SiteRt r;
                if (!siteRt.TryGetValue(w.Id, out r)) continue;
                Unload(r);
                if (reopen && r.RoadOff) RoadsOn(w, r);
            }
        }

        // ------------------------------------------------------------------ what you see on site
        private Vector3 At(Work w, float x, float y)
        {
            Vector3 p = Pos(w) + Right(w.Heading) * x + Fwd(w.Heading) * y;
            p.Z = Ground(p);
            return p;
        }

        private void Add(SiteRt r, Entity e) { if (e != null) r.Ents.Add(e); }

        private void Build(Work w, SiteRt r, string state)
        {
            r.State = state;
            float h = w.Heading;
            bool dwp = w.Kind == WorkKind.WaterMain || w.Kind == WorkKind.WaterBreak;
            string crew1 = dwp ? "s_m_y_dwservice_01" : "s_m_y_construct_01", crew2 = dwp ? "s_m_y_dwservice_02" : "s_m_y_construct_02";

            if (state == "P")
            {
                // Temporary "No Parking" postings on both curbs, 72 hours ahead.
                foreach (float y in new[] { -20f, 0f, 20f })
                {
                    Add(r, SpawnProp("prop_consign_01a", At(w, 6.8f, y), h + 90f, true));
                    Add(r, SpawnProp("prop_consign_01a", At(w, -6.8f, y), h - 90f, true));
                }
                return;
            }

            bool working = state == "W";
            if (Rules.FullClosure(w.Kind))
            {
                // Street closed: barricades at both ends, ROAD CLOSED / DETOUR signs, arrow boards.
                foreach (float y in new[] { -24f, 24f })
                {
                    for (float x = -6f; x <= 6.1f; x += 3f) Add(r, SpawnProp("prop_barrier_work06a", At(w, x, y), h, true));
                    Add(r, SpawnProp("prop_consign_02a", At(w, 5.5f, y * 1.15f), y < 0 ? h : h + 180f, true));
                    Add(r, SpawnProp("prop_trafficdiv_01", At(w, 0f, y * 1.3f), y < 0 ? h : h + 180f, true));
                }
                if (working)
                {
                    Add(r, SpawnTruck(dwp ? "utillitruck3" : "tiptruck", At(w, 2.2f, 9f), h));
                    Add(r, SpawnTruck(dwp ? "utillitruck2" : "utillitruck3", At(w, -2.2f, -9f), h + 180f));
                    Add(r, SpawnWorker(crew1, At(w, 0f, 0f), h, "WORLD_HUMAN_CONST_DRILL"));
                    Add(r, SpawnWorker(crew2, At(w, 2.5f, 3f), h + 90f, "WORLD_HUMAN_HAMMERING"));
                    Add(r, SpawnWorker(crew1, At(w, -3f, -4f), h - 45f, "WORLD_HUMAN_CLIPBOARD"));
                    if (Night()) { Add(r, SpawnProp("prop_worklight_04b", At(w, 5f, 0f), h - 90f, true)); Add(r, SpawnProp("prop_worklight_04b", At(w, -5f, 2f), h + 90f, true)); }
                }
                return;
            }

            // Lane closure in the right lane: taper, closed lane, taper back. Work-zone speed for NPC traffic.
            bool night = w.Kind == WorkKind.FreewayNight;
            float lead = night ? 80f : 25f, step = night ? 8f : 5f;
            for (float y = -lead - 15f; y <= 25f; y += step)
            {
                float x = y < -15f ? 5.3f - (5.3f - 1.75f) * (y + lead + 15f) / lead : y > 15f ? 1.75f + (y - 15f) * .35f : 1.75f;
                Add(r, SpawnProp(night ? "prop_roadcone01a" : "prop_roadcone02a", At(w, x, y), h, true));
            }
            if (night) Add(r, SpawnProp("prop_trafficdiv_02", At(w, 3.5f, -lead - 20f), h, true));
            else Add(r, SpawnProp("prop_consign_01b", At(w, 6.2f, -lead - 22f), h, true));
            Vector3 c = Pos(w);
            r.SpeedZone = Function.Call<int>(Hash.ADD_ROAD_NODE_SPEED_ZONE, c.X, c.Y, c.Z, 45f, night ? 15f : 8f, false);
            if (working)
            {
                Add(r, SpawnTruck(night ? "utillitruck" : dwp ? "utillitruck3" : "tiptruck", At(w, 3.5f, 9f), h));
                Add(r, SpawnWorker(crew1, At(w, 3.5f, 0f), h, w.Kind == WorkKind.UtilityCut ? "WORLD_HUMAN_CONST_DRILL" : "WORLD_HUMAN_HAMMERING"));
                Add(r, SpawnWorker(crew2, At(w, 4.5f, 3f), h + 120f, "WORLD_HUMAN_CLIPBOARD"));
                if (!night) Add(r, SpawnWorker(crew2, At(w, 6f, -lead - 12f), h + 180f, "WORLD_HUMAN_CAR_PARK_ATTENDANT"));   // flagger facing traffic
                if (night || Night()) { Add(r, SpawnProp("prop_worklight_04b", At(w, 5.8f, -3f), h - 90f, true)); Add(r, SpawnProp("prop_worklight_04b", At(w, 5.8f, 6f), h - 90f, true)); }
            }
            else
            {
                // Trench left between shifts: covered, fenced, signed.
                Add(r, SpawnProp("prop_barrier_work05", At(w, 3.5f, -6f), h, true));
                Add(r, SpawnProp("prop_barrier_work05", At(w, 3.5f, 6f), h, true));
                Add(r, SpawnProp("prop_cons_plyboard_01", At(w, 3.5f, 0f), h, true));
            }
        }

        private static bool Night()
        {
            int hr = Function.Call<int>(Hash.GET_CLOCK_HOURS);
            return hr >= 19 || hr < 7;
        }
    }
}

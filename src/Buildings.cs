using System;
using System.Collections.Generic;
using GTA;
using GTA.Math;
using GTA.Native;

namespace CityWorks
{
    // New buildings on real vacant lots: shipping-container modular housing, the way LA actually built
    // "Hope on Alvarado" (2022). Permit + fence, grading, foundation, a crane setting the modules floor by
    // floor, stairs and scaffolding, then a finished, lit-up building. Progress counts only real construction
    // hours (LAMC 41.40) and follows the in-game calendar, saved between sessions.
    public sealed partial class CityScript
    {
        private sealed class PlotRt
        {
            public readonly List<Entity> Ents = new List<Entity>();
            public readonly List<Entity> Modules = new List<Entity>();
            public Phase Shown = (Phase)(-1);
            public bool Crew, Loaded;
        }

        private readonly Dictionary<int, PlotRt> plotRt = new Dictionary<int, PlotRt>();
        private readonly Dictionary<int, Vector3[]> sizes = new Dictionary<int, Vector3[]>();
        private const string ModuleModel = "prop_container_01a";

        private PlotRt Rt(Plot p)
        {
            PlotRt r;
            if (!plotRt.TryGetValue(p.Id, out r)) { r = new PlotRt(); plotRt[p.Id] = r; }
            return r;
        }

        private static Vector3 Pos(Plot p) { return new Vector3(p.X, p.Y, p.Z); }

        private void PlotsTick(Ped me, long minute, long elapsed)
        {
            int active = 0;
            foreach (Plot p in plots) if (Rules.PhaseOf(p.Worked, buildScale) != Phase.Done) active++;
            if (elapsed > 0 && active < maxPlots && Rules.Roll(plotsPerWeek / 7.0, elapsed, rng.NextDouble()) && Rules.BuildZone(Zone(me.Position)))
                NewPlot(me, minute, false);

            DateTime d = Rules.ToDate(minute);
            bool crewHours = Rules.BuildingNow(d.DayOfWeek, d.Hour);
            foreach (Plot p in plots)
            {
                Phase before = Rules.PhaseOf(p.Worked, buildScale);
                if (minute > p.LastSeen && before != Phase.Done) { p.Worked += Rules.WorkMinutesBetween(p.LastSeen, minute); dirty = true; }
                p.LastSeen = minute;
                Phase ph = Rules.PhaseOf(p.Worked, buildScale);
                if (ph != before && Flat(me.Position, Pos(p)) < 600f)
                    Tell(ph == Phase.Done ? "~g~Delivered~s~: modular building of " + p.Floors * p.PerFloor + " homes, " + World.GetStreetName(Pos(p)) : "~o~Construction~s~ " + World.GetStreetName(Pos(p)) + ": " + Rules.PhaseLabel(ph));

                PlotRt r = Rt(p);
                float dist = Flat(me.Position, Pos(p));
                if (dist > 330f) { if (r.Loaded) UnloadPlot(r); continue; }
                if (dist > 250f) continue;
                bool crew = crewHours && ph != Phase.Done;
                if (!r.Loaded || r.Shown != ph || r.Crew != crew) { UnloadPlot(r); BuildPlot(p, r, ph, crew); }
                SyncModules(p, r, ph, Rules.PhaseProgress(p.Worked, buildScale));
            }
        }

        // ------------------------------------------------------------------ finding a vacant lot
        // A lot beside a street: flat bare ground (dirt, gravel, dry grass), nothing standing on it, at street level.
        private bool NewPlot(Ped me, long minute, bool demo)
        {
            for (int tries = 0; tries < 10; tries++)
            {
                double a = rng.NextDouble() * Math.PI * 2, dd = demo ? 20 + rng.NextDouble() * 110 : 90 + rng.NextDouble() * 160;
                Vector3 q = me.Position + new Vector3((float)(Math.Cos(a) * dd), (float)(Math.Sin(a) * dd), 0f);
                if (!Function.Call<bool>(Hash.GET_CLOSEST_VEHICLE_NODE_WITH_HEADING, q.X, q.Y, q.Z, outPos, outHead, 1, 3f, 0)) continue;
                Vector3 n = outPos.GetResult<Vector3>();
                float h = outHead.GetResult<float>();
                if (!demo && !Rules.BuildZone(Zone(n))) continue;
                RoadKind road = Rules.Classify(World.GetStreetName(n));
                if (road == RoadKind.Freeway || road == RoadKind.Highway) continue;
                foreach (float side in new[] { 1f, -1f })
                {
                    Vector3 c = n + Right(h) * (side * 24f);
                    if (!Vacant(c, h, n.Z, me)) continue;
                    bool clash = false;
                    foreach (Plot o in plots) if (Flat(Pos(o), c) < 70f) clash = true;
                    foreach (Work o in works) if (Flat(Pos(o), c) < 50f) clash = true;
                    if (clash) continue;
                    // Front of the building faces the street.
                    Vector3 toRoad = n - c;
                    float face = (float)(Math.Atan2(-toRoad.X, toRoad.Y) * 180.0 / Math.PI);
                    Plot p = new Plot { Id = nextId++, X = c.X, Y = c.Y, Z = Ground(c), Heading = face, Worked = 0, LastSeen = minute, Floors = 2 + rng.Next(2), PerFloor = 4 + rng.Next(2) };
                    plots.Add(p);
                    dirty = true;
                    Log("PLOT_NEW #" + p.Id + " " + World.GetStreetName(n) + " " + Zone(c) + " " + p.Floors + "x" + p.PerFloor);
                    Tell("~o~Building permit~s~: " + p.Floors * p.PerFloor + " modular homes, " + World.GetStreetName(n) + " (Zone " + Zone(c) + ")");
                    return true;
                }
            }
            return false;
        }

        private bool Vacant(Vector3 c, float h, float streetZ, Ped me)
        {
            float[] hs = new float[9];
            bool[] blocked = new bool[9], road = new bool[9];
            int k = 0;
            foreach (float x in new[] { -9f, 0f, 9f })
                foreach (float y in new[] { -8f, 0f, 8f })
                {
                    Vector3 p = c + Fwd(h) * x + Right(h) * y;
                    RaycastResult r = World.Raycast(p + new Vector3(0f, 0f, 40f), p - new Vector3(0f, 0f, 40f), IntersectFlags.Map | IntersectFlags.Objects | IntersectFlags.Vehicles | IntersectFlags.Foliage, me);
                    if (!r.DidHit) { hs[k] = float.NaN; blocked[k] = true; k++; continue; }
                    hs[k] = r.HitPosition.Z;
                    blocked[k] = r.HitEntity != null || !Rules.VacantGround(r.MaterialHash.ToString());
                    road[k] = Function.Call<bool>(Hash.IS_POINT_ON_ROAD, p.X, p.Y, r.HitPosition.Z, 0);
                    k++;
                }
            OutputArgument wh = new OutputArgument();
            bool water = Function.Call<bool>(Hash.GET_WATER_HEIGHT, c.X, c.Y, c.Z + 2f, wh);
            if (!Rules.LotOk(hs, blocked, road, water, .9f)) return false;
            return Math.Abs(hs[4] - streetZ) < 3f;   // at street level, not a roof
        }

        private void DemoBuild(Ped me, long minute)
        {
            foreach (Plot p in plots)
            {
                if (Flat(me.Position, Pos(p)) > 150f) continue;
                Phase ph = Rules.PhaseOf(p.Worked, buildScale);
                if (ph == Phase.Done) continue;
                p.Worked = Rules.PhaseStart(ph + 1, buildScale);
                dirty = true;
                GTA.UI.Notification.PostTicker("~o~Construction~s~ advanced: " + Rules.PhaseLabel(ph + 1), false, false);
                return;
            }
            bool ok = NewPlot(me, minute, true);
            GTA.UI.Notification.PostTicker(ok ? "~o~Construction~s~: vacant lot found, permit posted. Press again to advance one phase." : "~o~Construction~s~: no flat, empty vacant lot near you (dirt, gravel, grass).", false, false);
        }

        // ------------------------------------------------------------------ what stands on the lot
        private Vector3[] Size(string model)
        {
            Model m = new Model(model);
            Vector3[] s;
            if (sizes.TryGetValue(m.Hash, out s)) return s;
            if (!m.IsInCdImage || !m.Request(800)) return null;
            OutputArgument a = new OutputArgument(), b = new OutputArgument();
            Function.Call(Hash.GET_MODEL_DIMENSIONS, m.Hash, a, b);
            s = new[] { a.GetResult<Vector3>(), b.GetResult<Vector3>() };
            sizes[m.Hash] = s;
            return s;
        }

        // Lot frame: u along the street, v toward the street (front), origin at the lot centre.
        private Vector3 LotAt(Plot p, float u, float v, float z)
        {
            float h = p.Heading;
            Vector3 q = Pos(p) + Right(h) * u + Fwd(h) * v;
            q.Z = p.Z + z;
            return q;
        }

        private void BuildPlot(Plot p, PlotRt r, Phase ph, bool crew)
        {
            r.Loaded = true;
            r.Shown = ph;
            r.Crew = crew;
            float h = p.Heading, halfU = p.PerFloor * 1.4f + 3f, halfV = 9f;
            if (ph != Phase.Done)
            {
                // Chain-link construction fence on three sides and the back, gate gap at the front.
                Vector3[] fs = Size("prop_fncconstruc_02a");
                float seg = fs == null ? 3f : Math.Max(1.5f, Math.Max(fs[1].X - fs[0].X, fs[1].Y - fs[0].Y));
                for (float u = -halfU; u <= halfU; u += seg)
                {
                    Add(r, SpawnProp("prop_fncconstruc_02a", Ground2(LotAt(p, u, -halfV, 0f)), h, false));
                    if (Math.Abs(u) > 4f) Add(r, SpawnProp("prop_fncconstruc_02a", Ground2(LotAt(p, u, halfV, 0f)), h, false));
                }
                for (float v = -halfV + seg; v < halfV; v += seg)
                {
                    Add(r, SpawnProp("prop_fncconstruc_02a", Ground2(LotAt(p, -halfU, v, 0f)), h + 90f, false));
                    Add(r, SpawnProp("prop_fncconstruc_02a", Ground2(LotAt(p, halfU, v, 0f)), h + 90f, false));
                }
                Add(r, SpawnProp("sum_prop_ac_constructsign_01a", Ground2(LotAt(p, -halfU + 1f, halfV + 1.2f, 0f)), h, true));
                Add(r, SpawnProp("prop_portacabin01", Ground2(LotAt(p, halfU - 4f, -halfV + 3f, 0f)), h, true));
                Add(r, SpawnProp("prop_portaloo_01a", Ground2(LotAt(p, -halfU + 1.5f, -halfV + 1.5f, 0f)), h, true));
            }
            if (ph == Phase.Grading)
            {
                Add(r, SpawnTruck("bulldozer", Ground2(LotAt(p, -3f, 0f, 0f)), h + 30f));
                Add(r, SpawnTruck("tiptruck", Ground2(LotAt(p, 4f, 4f, 0f)), h + 180f));
                Add(r, SpawnProp("prop_skip_01a", Ground2(LotAt(p, halfU - 2f, 4f, 0f)), h, true));
            }
            if (ph == Phase.Foundation)
            {
                Add(r, SpawnProp("prop_rebar_pile01", Ground2(LotAt(p, -4f, -3f, 0f)), h, true));
                Add(r, SpawnProp("prop_rebar_pile02", Ground2(LotAt(p, 2f, -4f, 0f)), h + 20f, true));
                Add(r, SpawnProp("prop_cons_cements01", Ground2(LotAt(p, 5f, 2f, 0f)), h, true));
                Add(r, SpawnProp("prop_plywoodpile_01a", Ground2(LotAt(p, -6f, 3f, 0f)), h, true));
                if (crew) Add(r, SpawnTruck("mixer", Ground2(LotAt(p, 0f, halfV + 4f, 0f)), h + 90f));
            }
            if (ph == Phase.Modules)
            {
                Add(r, SpawnProp("prop_crane_01_truck1", Ground2(LotAt(p, halfU + 5f, 2f, 0f)), h, true));
                Add(r, SpawnTruck("flatbed", Ground2(LotAt(p, -halfU - 4f, halfV + 3f, 0f)), h + 90f));
            }
            if (ph == Phase.Finishing)
            {
                for (int f = 0; f < p.Floors; f++)
                    for (float u = -halfU + 3f; u <= halfU - 3f; u += 2.6f)
                        Add(r, SpawnProp("prop_scafold_frame2a", LotAt(p, u, 4.2f, f * 2.65f), h, false));
                Add(r, SpawnProp("prop_conslift_base", Ground2(LotAt(p, -halfU + 2f, 4.5f, 0f)), h, true));
            }
            if (ph == Phase.Done)
            {
                // Exterior stair tower at the end and balcony railings on the upper floors.
                for (int f = 1; f < p.Floors; f++)
                {
                    Add(r, SpawnProp("prop_scafold_frame1a", LotAt(p, -halfU + 2.2f, 0f, f * 2.65f - 2.6f), h + 90f, false));
                    for (float u = -halfU + 4f; u <= halfU - 3f; u += 2.5f) Add(r, SpawnProp("prop_ld_balcfnc_01a", LotAt(p, u, 3.4f, f * 2.65f), h, false));
                }
            }
            if (crew && ph != Phase.Done)
            {
                string[] jobs = { "WORLD_HUMAN_HAMMERING", "WORLD_HUMAN_CONST_DRILL", "WORLD_HUMAN_WELDING", "WORLD_HUMAN_CLIPBOARD", "WORLD_HUMAN_HAMMERING" };
                int n = ph == Phase.Posted ? 1 : 4;
                for (int i = 0; i < n; i++)
                    Add(r, SpawnWorker(i % 2 == 0 ? "s_m_y_construct_01" : "s_m_y_construct_02", Ground2(LotAt(p, -halfU + 3f + i * (halfU * 2f - 6f) / Math.Max(1, n - 1), 5.5f, 0f)), h + 180f, jobs[i]));
            }
        }

        private static Vector3 Ground2(Vector3 p) { p.Z = Ground(p); return p; }

        // Modules appear one by one as the crane sets them (floor by floor), and stay once the building is done.
        private void SyncModules(Plot p, PlotRt r, Phase ph, float progress)
        {
            Vector3[] s = Size(ModuleModel);
            if (s == null) return;
            float sx = s[1].X - s[0].X, sy = s[1].Y - s[0].Y, sz = s[1].Z - s[0].Z;
            bool longX = sx > sy;
            float len = longX ? sx : sy, wid = longX ? sy : sx;
            List<float[]> layout = Rules.ModuleLayout(len, wid, sz, p.Floors, p.PerFloor, .3f);
            int want = Rules.ModulesPlaced(ph, progress, layout.Count);
            while (r.Modules.Count > want) { Entity e = r.Modules[r.Modules.Count - 1]; if (e != null && e.Exists()) e.Delete(); r.Modules.RemoveAt(r.Modules.Count - 1); }
            while (r.Modules.Count < want)
            {
                float[] o = layout[r.Modules.Count];
                // Long side running back from the street; the model's own long axis decides the extra 90 degrees.
                float heading = p.Heading + (longX ? 90f : 0f);
                Vector3 at = LotAt(p, o[0], -1f, o[2] - sz * .5f - s[0].Z);
                Prop m = SpawnProp(ModuleModel, at, heading, false);
                r.Modules.Add(m);
                if (m == null) break;
            }
        }

        private void UnloadPlot(PlotRt r)
        {
            Drop(r.Ents);
            Drop(r.Modules);
            r.Loaded = false;
            r.Shown = (Phase)(-1);
        }

        private void UnloadPlots() { foreach (PlotRt r in plotRt.Values) UnloadPlot(r); }

        private void Add(PlotRt r, Entity e) { if (e != null) r.Ents.Add(e); }

        // Lived-in at night: warm light in most flats of a finished building.
        private void PlotsFrame(Ped me)
        {
            if (!Night()) return;
            foreach (Plot p in plots)
            {
                if (Rules.PhaseOf(p.Worked, buildScale) != Phase.Done || Flat(me.Position, Pos(p)) > 200f) continue;
                PlotRt r;
                if (!plotRt.TryGetValue(p.Id, out r) || !r.Loaded) continue;
                for (int i = 0; i < r.Modules.Count; i++)
                {
                    if ((p.Id * 7 + i * 13) % 10 < 3) continue;   // a few flats empty or asleep
                    Entity m = r.Modules[i];
                    if (m == null || !m.Exists()) continue;
                    Vector3 c = m.Position + Fwd(p.Heading) * 1.6f;
                    Function.Call(Hash.DRAW_LIGHT_WITH_RANGE, c.X, c.Y, c.Z, 255, 196, 120, 4.5f, 1.4f);
                }
            }
        }
    }
}

using System;
using System.Collections.Generic;
using GTA;
using GTA.Math;
using GTA.Native;

namespace CityWorks
{
    // Thunderstorms knock traffic signals out. A dead signal is legally an all-way stop (CVC 21800(d)), but half
    // the drivers don't treat it that way: some roll through, some blow through at speed, and cars collide in the
    // box (RealCrash handles the wrecks, the 911 calls and the ambulance). A crash makes the call a priority.
    // An officer arrives, stands in the intersection and lets each direction go in turn; LADOT then puts up
    // temporary STOP signs and a signal crew with a bucket truck repairs the controller.
    public sealed partial class CityScript
    {
        private sealed class Jn
        {
            public Vector3 Center;
            public readonly List<Prop> Poles = new List<Prop>();
            public readonly List<Entity> Ents = new List<Entity>();
            public readonly Dictionary<int, CarRt> Cars = new Dictionary<int, CarRt>();
            public long FailedAt, PoliceAt, SignsAt, CrewAt, FixedAt;
            public bool Crash, Signs, RefSet;
            public float Ref;
            public int ManagedSince, OfficerStage, StageAt;
            public Ped Officer, Tech;
            public Vehicle PCar, Truck;
            public Vector3 Park;
        }

        private sealed class CarRt
        {
            public Vehicle V;
            public Crossing Mode;
            public int StopUntil, HoldAt;
            public bool Braked, Going;
        }

        private static readonly string[] LightModels =
        {
            "prop_traffic_01a", "prop_traffic_01b", "prop_traffic_01d", "prop_traffic_02a", "prop_traffic_02b", "prop_traffic_03a", "prop_traffic_03b"
        };

        private readonly List<Jn> junctions = new List<Jn>();
        private Model[] lightModels;
        private int nextCars;

        private static readonly int Careful = (int)(VehicleDrivingFlags.StopForVehicles | VehicleDrivingFlags.StopForPeds | VehicleDrivingFlags.SteerAroundObjects | VehicleDrivingFlags.SteerAroundStationaryVehicles);
        private static readonly int Reckless = (int)(VehicleDrivingFlags.SteerAroundObjects | VehicleDrivingFlags.SteerAroundStationaryVehicles);

        // ------------------------------------------------------------------ outages
        private void SignalsTick(Ped me, int now, long minute, long elapsed)
        {
            bool thunder = World.Weather == Weather.ThunderStorm, rain = World.Weather == Weather.Raining;
            object hurricane = AppDomain.CurrentDomain.GetData("LS_WEATHER_OVERRIDE");   // Extreme Weather storm running
            double p = Rules.FailPerMinute(thunder, rain, hurricane is bool && (bool)hurricane);
            if (p > 0 && elapsed > 0 && junctions.Count < 3 && rng.NextDouble() < 1 - Math.Pow(1 - p, elapsed))
            {
                List<Jn> near = FindJunctions(me.Position, 260f);
                if (near.Count > 0) Fail(near[rng.Next(near.Count)], minute, "orage");
            }

            for (int i = junctions.Count - 1; i >= 0; i--)
            {
                Jn j = junctions[i];
                if (Flat(me.Position, j.Center) > 500f) { Forget(j); junctions.RemoveAt(i); continue; }
                foreach (CarRt c in j.Cars.Values)
                    if (!j.Crash && c.V != null && c.V.Exists() && c.V.HasCollided && Flat(c.V.Position, j.Center) < 30f)
                    {
                        j.Crash = true;
                        j.PoliceAt = Math.Min(j.PoliceAt, minute + Rules.PoliceEtaMinutes(true, rng.NextDouble()));
                        Log("SIGNAL_CRASH -> police " + When(j.PoliceAt));
                        break;
                    }
                if (policeOn && j.Officer == null && minute >= j.PoliceAt) SpawnOfficer(j, me, now);
                if (j.Officer != null) OfficerStep(j, now);
                if (!j.Signs && minute >= j.SignsAt) PlaceStopSigns(j);
                if (j.Tech == null && j.FixedAt == 0 && minute >= j.CrewAt) SpawnCrew(j, minute);
                if (j.FixedAt > 0 && minute >= j.FixedAt) { Repair(j); junctions.RemoveAt(i); }
            }
            Publish();
        }

        // Traffic-light poles grouped into intersections.
        private List<Jn> FindJunctions(Vector3 around, float radius)
        {
            if (lightModels == null)
            {
                lightModels = new Model[LightModels.Length];
                for (int i = 0; i < LightModels.Length; i++) lightModels[i] = new Model(LightModels[i]);
            }
            List<Jn> found = new List<Jn>();
            foreach (Prop pole in World.GetNearbyProps(around, radius, lightModels))
            {
                if (pole == null || !pole.Exists()) continue;
                Jn hit = null;
                foreach (Jn j in found) if (Flat(j.Center, pole.Position) < 32f) hit = j;
                if (hit == null) { hit = new Jn { Center = pole.Position }; found.Add(hit); }
                hit.Poles.Add(pole);
                Vector3 sum = Vector3.Zero;
                foreach (Prop q in hit.Poles) sum += q.Position;
                hit.Center = sum / hit.Poles.Count;
            }
            found.RemoveAll(j => j.Poles.Count < 2 || junctions.Exists(o => Flat(o.Center, j.Center) < 40f));
            return found;
        }

        private void Fail(Jn j, long minute, string why)
        {
            j.FailedAt = minute;
            j.PoliceAt = minute + Rules.PoliceEtaMinutes(false, rng.NextDouble());
            j.SignsAt = minute + Rules.StopSignsAfterMinutes(rng.NextDouble());
            j.CrewAt = minute + Rules.RepairCrewAfterMinutes(rng.NextDouble());
            // Controller in fail-safe: every head on steady red. Nobody has the right of way.
            foreach (Prop pole in j.Poles) if (pole.Exists()) Function.Call(Hash.SET_ENTITY_TRAFFICLIGHT_OVERRIDE, pole, 1);
            junctions.Add(j);
            Log("SIGNAL_FAIL " + why + " " + World.GetStreetName(j.Center) + " poles=" + j.Poles.Count + " police " + When(j.PoliceAt) + " crew " + When(j.CrewAt));
            Tell("~y~Signals out~s~: " + World.GetStreetName(j.Center) + ". Intersection = all-way STOP (CVC 21800(d)).");
        }

        private void DemoSignal(Ped me)
        {
            List<Jn> near = FindJunctions(me.Position, 160f);
            if (near.Count == 0 || junctions.Count >= 6) { GTA.UI.Notification.PostTicker("~y~Signals~s~: no signalized intersection within 160 m.", false, false); return; }
            near.Sort((a, b) => Flat(me.Position, a.Center).CompareTo(Flat(me.Position, b.Center)));
            Fail(near[0], Now(), "demo");
        }

        // Road Law LS reads this: no red-light ticket at a dead signal.
        private void Publish()
        {
            float[] xy = new float[junctions.Count * 2];
            for (int i = 0; i < junctions.Count; i++) { xy[2 * i] = junctions[i].Center.X; xy[2 * i + 1] = junctions[i].Center.Y; }
            AppDomain.CurrentDomain.SetData("CityWorks.DeadSignals", xy);
        }

        // ------------------------------------------------------------------ drivers at a dead signal (5 times a second)
        private void SignalsFrame(Ped me, int now)
        {
            if (junctions.Count == 0 || now < nextCars) return;
            nextCars = now + 200;
            foreach (Jn j in junctions) if (Flat(me.Position, j.Center) < 230f) Drivers(j, now);
        }

        private void Drivers(Jn j, int now)
        {
            foreach (Vehicle v in World.GetNearbyVehicles(j.Center, 45f))
            {
                if (v == null || !v.Exists() || v.IsDead || v.IsPersistent) continue;
                Ped d = v.Driver;
                if (d == null || !d.Exists() || d.IsDead || d.IsPlayer) continue;
                if (v.ClassType == VehicleClass.Emergency && v.IsSirenActive) continue;
                Vector3 f = v.ForwardVector; f.Z = 0f; f.Normalize();
                Vector3 to = j.Center - v.Position; to.Z = 0f;
                float dist = to.Length();
                CarRt c;
                if (!j.Cars.TryGetValue(v.Handle, out c))
                {
                    if (j.Cars.Count >= 24 || dist > 30f || dist < 6f || Vector3.Dot(f, to) < .6f * dist) continue;   // only cars heading into the box
                    c = new CarRt { V = v, Mode = Rules.CrossingOf(rng.NextDouble(), j.Signs) };
                    j.Cars[v.Handle] = c;
                    v.IsRecordingCollisions = true;
                    if (!j.RefSet) { j.Ref = v.Heading; j.RefSet = true; }
                }
                if (c.Going)
                {
                    if (dist > 28f && Vector3.Dot(f, to) < 0f)
                    {
                        Function.Call(Hash.TASK_VEHICLE_DRIVE_WANDER, d, v, 12f, 786603);
                        j.Cars.Remove(v.Handle);
                    }
                    continue;
                }
                if (j.ManagedSince != 0)
                {
                    // The officer's hand: one direction holds, the other goes.
                    if (!Rules.AxisGo(Rules.AxisOf(v.Heading, j.Ref), now, j.ManagedSince))
                    {
                        if (dist < 18f && now >= c.HoldAt) { c.HoldAt = now + 1000; Function.Call(Hash.TASK_VEHICLE_TEMP_ACTION, d, v, 27, 1300); }
                    }
                    else if (dist < 18f) Go(c, d, v, f, dist, false, 9f);
                    continue;
                }
                switch (c.Mode)
                {
                    case Crossing.StopFirst:
                        if (dist >= 13f) break;
                        if (!c.Braked)
                        {
                            c.Braked = true;
                            c.StopUntil = now + 800 + (int)(Rules.StopWaitSeconds(rng.NextDouble()) * 1000f);
                            Function.Call(Hash.TASK_VEHICLE_TEMP_ACTION, d, v, 27, c.StopUntil - now);
                        }
                        else if (now >= c.StopUntil) Go(c, d, v, f, dist, false, 8f);
                        break;
                    case Crossing.Roll:
                        if (dist < 12f) Go(c, d, v, f, dist, false, 7f);
                        break;
                    default:
                        if (dist < 20f) Go(c, d, v, f, dist, true, Math.Max(12f, v.Speed));   // never even slows down
                        break;
                }
            }
        }

        // Straight across the box to the far side, then back to normal driving.
        private static void Go(CarRt c, Ped d, Vehicle v, Vector3 f, float dist, bool reckless, float speed)
        {
            c.Going = true;
            Vector3 exit = v.Position + f * (dist + 30f);
            Function.Call(Hash.TASK_VEHICLE_DRIVE_TO_COORD, d, v, exit.X, exit.Y, exit.Z, speed, 1, v.Model.Hash, reckless ? Reckless : Careful, 5f, 1f);
        }

        // ------------------------------------------------------------------ the officer in the box
        private void SpawnOfficer(Jn j, Ped me, int now)
        {
            j.PoliceAt = long.MaxValue;   // one try per call
            Vector3 dir = Fwd((float)(rng.NextDouble() * 360.0));
            Vector3 q = j.Center + dir * 140f;
            if (!Function.Call<bool>(Hash.GET_CLOSEST_VEHICLE_NODE_WITH_HEADING, q.X, q.Y, q.Z, outPos, outHead, 1, 3f, 0)) return;
            Vector3 start = outPos.GetResult<Vector3>();
            Vehicle car = SpawnTruck("police", start, outHead.GetResult<float>(), false);
            if (car == null) return;
            Ped cop = SpawnWorker("s_m_y_cop_01", start + new Vector3(0f, 0f, 2f), 0f, null);
            if (cop == null) { car.Delete(); return; }
            cop.SetIntoVehicle(car, VehicleSeat.Driver);
            cop.BlockPermanentEvents = true;
            car.IsSirenActive = true;
            Function.Call(Hash.SET_VEHICLE_HAS_MUTED_SIRENS, car, true);   // code 2: lights, no siren
            Vector3 toCar = start - j.Center; toCar.Z = 0f; toCar.Normalize();
            j.Park = j.Center + toCar * 16f + Right((float)(Math.Atan2(-toCar.X, toCar.Y) * 180.0 / Math.PI)) * 4f;
            Function.Call(Hash.TASK_VEHICLE_DRIVE_TO_COORD, cop, car, j.Park.X, j.Park.Y, j.Park.Z, 14f, 1, car.Model.Hash, 786603, 6f, 1f);
            j.Officer = cop; j.PCar = car; j.OfficerStage = 1; j.StageAt = now;
            j.Ents.Add(cop); j.Ents.Add(car);
            Log("SIGNAL_POLICE dispatched");
        }

        private void OfficerStep(Jn j, int now)
        {
            if (j.Officer == null || !j.Officer.Exists() || j.Officer.IsDead) { j.Officer = null; j.ManagedSince = 0; return; }
            if (j.OfficerStage == 1 && (j.PCar == null || !j.PCar.Exists() || Flat(j.PCar.Position, j.Park) < 9f || now - j.StageAt > 70000))
            {
                j.OfficerStage = 2; j.StageAt = now;
                if (j.PCar != null && j.PCar.Exists()) j.Officer.Task.LeaveVehicle(j.PCar, LeaveVehicleFlags.LeaveDoorOpen);
            }
            else if (j.OfficerStage == 2)
            {
                if (j.Officer.IsInVehicle()) return;
                if (Flat(j.Officer.Position, j.Center) > 2.5f && now - j.StageAt < 30000)
                {
                    if (j.Officer.IsStopped) j.Officer.Task.FollowNavMeshTo(j.Center, PedMoveBlendRatio.Walk, 25000, .8f, (FollowNavMeshFlags)0, j.Ref);
                    return;
                }
                j.OfficerStage = 3;
                j.ManagedSince = now;
                Function.Call(Hash.TASK_START_SCENARIO_AT_POSITION, j.Officer, "WORLD_HUMAN_CAR_PARK_ATTENDANT", j.Center.X, j.Center.Y, j.Officer.Position.Z, j.Ref, 0, false, true);
                Tell("~b~LSPD~s~: an officer is directing traffic at the intersection.");
                Log("SIGNAL_POLICE directing traffic");
            }
        }

        // ------------------------------------------------------------------ LADOT
        private void PlaceStopSigns(Jn j)
        {
            j.Signs = true;
            foreach (CarRt c in j.Cars.Values) if (!c.Going) c.Mode = Rules.CrossingOf(rng.NextDouble(), true);
            for (int k = 0; k < 4; k++)
            {
                float a = j.Ref + k * 90f;
                Vector3 at = j.Center - Fwd(a) * 12f + Right(a) * 6f;
                at.Z = Ground(at);
                Entity s = SpawnProp("prop_sign_road_01a", at, a + 180f, true);   // facing the drivers coming in
                if (s != null) j.Ents.Add(s);
            }
            Tell("~y~LADOT~s~: temporary STOP signs posted, " + World.GetStreetName(j.Center) + ".");
            Log("SIGNAL_STOPSIGNS");
        }

        private void SpawnCrew(Jn j, long minute)
        {
            Prop pole = j.Poles.Find(p => p.Exists());
            Vector3 at = pole != null ? pole.Position : j.Center + Fwd(j.Ref) * 10f;
            Vector3 away = at - j.Center; away.Z = 0f; away.Normalize();
            Vector3 truckAt = at + away * 4f; truckAt.Z = Ground(truckAt);
            j.Truck = SpawnTruck("utillitruck3", truckAt, j.Ref, true);   // bucket truck
            j.Tech = SpawnWorker("s_m_y_construct_02", at + away * 1.2f, (float)(Math.Atan2(away.X, -away.Y) * 180.0 / Math.PI), "WORLD_HUMAN_WELDING");
            if (j.Truck != null) j.Ents.Add(j.Truck);
            if (j.Tech != null) j.Ents.Add(j.Tech);
            j.FixedAt = minute + Rules.RepairMinutes(rng.NextDouble());
            Log("SIGNAL_CREW on site, fixed " + When(j.FixedAt));
        }

        private void Repair(Jn j)
        {
            foreach (Prop pole in j.Poles) if (pole.Exists()) Function.Call(Hash.SET_ENTITY_TRAFFICLIGHT_OVERRIDE, pole, 3);   // back to its own cycle
            Release(j);
            Tell("~g~Signals repaired~s~: " + World.GetStreetName(j.Center) + ".");
            Log("SIGNAL_FIXED");
            Publish();
        }

        private static void Release(Jn j)
        {
            foreach (CarRt c in j.Cars.Values)
            {
                if (c.V == null || !c.V.Exists()) continue;
                Ped d = c.V.Driver;
                if (d != null && d.Exists() && !d.IsPlayer) Function.Call(Hash.TASK_VEHICLE_DRIVE_WANDER, d, c.V, 12f, 786603);
            }
            j.Cars.Clear();
            Drop(j.Ents);
            j.Officer = null; j.Tech = null; j.PCar = null; j.Truck = null; j.ManagedSince = 0;
        }

        private static void Forget(Jn j)
        {
            foreach (Prop pole in j.Poles) if (pole != null && pole.Exists()) Function.Call(Hash.SET_ENTITY_TRAFFICLIGHT_OVERRIDE, pole, 3);
            Release(j);
        }

        private void ClearJunctions()
        {
            foreach (Jn j in junctions) Forget(j);
            junctions.Clear();
            Publish();
        }
    }
}

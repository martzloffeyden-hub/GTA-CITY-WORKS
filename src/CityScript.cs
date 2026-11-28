using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows.Forms;
using GTA;
using GTA.Math;
using GTA.Native;

namespace CityWorks
{
    // CITY WORKS LS: the city is no longer frozen. Road works with detours, modular buildings
    // built over game weeks, signals that fail during thunderstorms (pile-ups
    // until an officer directs traffic, then temporary STOP signs and LADOT repair).
    // Nothing here restricts the player: closures re-route NPC traffic, the player can drive anywhere.
    public sealed partial class CityScript : Script
    {
        private const string IniPath = @"scripts\CityWorks.ini";
        private const string LogPath = @"scripts\CityWorks.log";
        private const string SavePath = @"scripts\CityWorks.state";
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private readonly Random rng = new Random();

        // ---- config
        private bool enabled = true, notify = true, worksOn = true, buildOn = true, signalsOn = true, policeOn = true;
        private float worksPerDay = 4f, breaksPerDay = .4f, plotsPerWeek = 2f, buildScale = 1f;
        private int maxWorks = 8, maxPlots = 4;
        private Keys demoWork = Keys.G, demoSignal = Keys.Z, demoBuild = Keys.G;

        // ---- city state (saved)
        private readonly List<Work> works = new List<Work>();
        private readonly List<Plot> plots = new List<Plot>();
        private int nextId = 1;
        private bool dirty, suspended;
        private long lastMinute = -1;
        private int nextSlow, nextSave;

        public CityScript()
        {
            LoadConfig();
            Load();
            Tick += OnTick;
            KeyDown += OnKeyDown;
            Aborted += (s, e) => Shutdown();
            Log("INIT CityWorks 1.0 works=" + works.Count + " plots=" + plots.Count);
        }

        private void LoadConfig()
        {
            try
            {
                ScriptSettings c = ScriptSettings.Load(IniPath);
                enabled = c.GetValue("General", "Enabled", true);
                notify = c.GetValue("General", "Notifications", true);
                worksOn = c.GetValue("RoadWorks", "Enabled", true);
                worksPerDay = Rules.Clamp(c.GetValue<float>("RoadWorks", "NewSitesPerDay", 4f, Inv), 0f, 40f);
                breaksPerDay = Rules.Clamp(c.GetValue<float>("RoadWorks", "WaterMainBreaksPerDay", .4f, Inv), 0f, 10f);
                maxWorks = Rules.Clamp(c.GetValue("RoadWorks", "MaxSites", 8), 0, 30);
                buildOn = c.GetValue("Buildings", "Enabled", true);
                plotsPerWeek = Rules.Clamp(c.GetValue<float>("Buildings", "NewPlotsPerWeek", 2f, Inv), 0f, 50f);
                maxPlots = Rules.Clamp(c.GetValue("Buildings", "MaxPlots", 4), 0, 20);
                buildScale = Rules.Clamp(c.GetValue<float>("Buildings", "DurationScale", 1f, Inv), .05f, 10f);
                signalsOn = c.GetValue("Signals", "StormOutages", true);
                policeOn = c.GetValue("Signals", "PoliceTrafficControl", true);
                demoWork = Key(c.GetValue("Keys", "DemoRoadWork", "Control+Shift+G"), Keys.G);
                demoSignal = Key(c.GetValue("Keys", "DemoSignalFailure", "Control+Shift+Z"), Keys.Z);
                demoBuild = Key(c.GetValue("Keys", "DemoBuilding", "Control+Alt+G"), Keys.G);
            }
            catch (Exception ex) { Log("CONFIG_ERROR " + ex.Message); }
        }

        // "Control+Shift+G" -> Keys with modifiers.
        private static Keys Key(string s, Keys fallback)
        {
            Keys r = Keys.None;
            foreach (string part in (s ?? "").Split('+'))
            {
                string p = part.Trim();
                if (p.Equals("Control", StringComparison.OrdinalIgnoreCase) || p.Equals("Ctrl", StringComparison.OrdinalIgnoreCase)) r |= Keys.Control;
                else if (p.Equals("Shift", StringComparison.OrdinalIgnoreCase)) r |= Keys.Shift;
                else if (p.Equals("Alt", StringComparison.OrdinalIgnoreCase)) r |= Keys.Alt;
                else { Keys k; if (Enum.TryParse(p, true, out k)) r |= k; }
            }
            return (r & Keys.KeyCode) == Keys.None ? fallback | Keys.Control | Keys.Shift : r;
        }

        // ------------------------------------------------------------------ clock
        // GTA months are 0-11.
        private static long Now()
        {
            return Rules.GameMinute(Function.Call<int>(Hash.GET_CLOCK_YEAR), Function.Call<int>(Hash.GET_CLOCK_MONTH) + 1,
                Function.Call<int>(Hash.GET_CLOCK_DAY_OF_MONTH), Function.Call<int>(Hash.GET_CLOCK_HOURS), Function.Call<int>(Hash.GET_CLOCK_MINUTES));
        }

        private static string When(long minute) { return Rules.ToDate(minute).ToString("dd/MM HH:mm", Inv); }

        // ------------------------------------------------------------------ loop
        private void OnTick(object sender, EventArgs e)
        {
            if (!enabled) return;
            Ped me = Game.Player.Character;
            if (me == null || !me.Exists()) return;
            int now = Game.GameTime;
            try
            {
                // Missions need the streets as Rockstar built them: everything is put back while one runs.
                if (Game.IsMissionActive || Function.Call<bool>(Hash.IS_CUTSCENE_ACTIVE))
                {
                    if (!suspended) { suspended = true; Suspend("mission"); }
                    return;
                }
                suspended = false;
                if (signalsOn) SignalsFrame(me, now);
                if (buildOn) PlotsFrame(me);
                if (now < nextSlow) return;
                nextSlow = now + 1000;
                long minute = Now();
                long elapsed = lastMinute < 0 ? 0 : minute - lastMinute;
                if (elapsed < 0 || elapsed > 7 * Rules.Day) elapsed = 0;   // save loaded or clock changed: no jump
                lastMinute = minute;
                if (worksOn) WorksTick(me, minute, elapsed);
                if (buildOn) PlotsTick(me, minute, elapsed);
                if (signalsOn) SignalsTick(me, now, minute, elapsed);
                if (dirty && now >= nextSave) { nextSave = now + 5000; Save(); }
            }
            catch (Exception ex)
            {
                Log("TICK_ERROR " + ex.GetType().Name + " " + ex.Message + " @ " + ex.StackTrace);
                nextSlow = now + 3000;
            }
        }

        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            if (!enabled) return;
            try
            {
                Ped me = Game.Player.Character;
                long minute = Now();
                if (e.KeyData == demoWork) DemoWork(me, minute);
                else if (e.KeyData == demoSignal) DemoSignal(me);
                else if (e.KeyData == demoBuild) DemoBuild(me, minute);
            }
            catch (Exception ex) { Log("KEY_ERROR " + ex.Message); }
        }

        private void Suspend(string why)
        {
            UnloadWorks(true);
            UnloadPlots();
            ClearJunctions();
            Log("SUSPEND " + why);
        }

        private void Shutdown()
        {
            try
            {
                Suspend("script stopped");
                if (dirty) Save();
            }
            catch { }
        }

        private void Tell(string text) { if (notify) GTA.UI.Notification.PostTicker(text, false, false); }

        // ------------------------------------------------------------------ save
        private void Load()
        {
            try
            {
                if (!File.Exists(SavePath)) return;
                Rules.Parse(File.ReadAllText(SavePath), works, plots);
                foreach (Work w in works) nextId = Math.Max(nextId, w.Id + 1);
                foreach (Plot p in plots) nextId = Math.Max(nextId, p.Id + 1);
            }
            catch (Exception ex)
            {
                Log("LOAD_ERROR " + ex.Message);
                try { File.Copy(SavePath, SavePath + ".bak_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", Inv), true); } catch { }
            }
        }

        private void Save()
        {
            try
            {
                string tmp = SavePath + ".tmp";
                File.WriteAllText(tmp, Rules.Serialize(works, plots));
                if (File.Exists(SavePath)) File.Replace(tmp, SavePath, null); else File.Move(tmp, SavePath);
                dirty = false;
            }
            catch (Exception ex) { Log("SAVE_ERROR " + ex.Message); }
        }

        // ------------------------------------------------------------------ spawning helpers (everything we create is ours to delete)
        private Prop SpawnProp(string model, Vector3 pos, float heading, bool ground)
        {
            Model m = new Model(model);
            if (!m.IsInCdImage || !m.Request(800)) { m.MarkAsNoLongerNeeded(); return null; }
            Prop p = Prop.Create(m, pos, false, false);
            m.MarkAsNoLongerNeeded();
            if (p == null || !p.Exists()) return null;
            p.Heading = heading;
            if (ground) Function.Call<bool>(Hash.PLACE_OBJECT_ON_GROUND_PROPERLY, p);
            p.IsPositionFrozen = true;
            p.IsPersistent = true;
            return p;
        }

        private Ped SpawnWorker(string model, Vector3 pos, float heading, string scenario)
        {
            Model m = new Model(model);
            if (!m.IsInCdImage || !m.Request(800)) { m.MarkAsNoLongerNeeded(); return null; }
            Ped p = Ped.Create(m, pos, heading);
            m.MarkAsNoLongerNeeded();
            if (p == null || !p.Exists()) return null;
            p.IsPersistent = true;
            p.BlockPermanentEvents = false;
            if (scenario != null) Function.Call(Hash.TASK_START_SCENARIO_AT_POSITION, p, scenario, pos.X, pos.Y, pos.Z, heading, 0, false, true);
            return p;
        }

        private Vehicle SpawnTruck(string model, Vector3 pos, float heading, bool locked = true)
        {
            Model m = new Model(model);
            if (!m.IsInCdImage || !m.Request(1000)) { m.MarkAsNoLongerNeeded(); return null; }
            Vehicle v = Vehicle.Create(m, pos, heading);
            m.MarkAsNoLongerNeeded();
            if (v == null || !v.Exists()) return null;
            v.IsPersistent = true;
            Function.Call(Hash.SET_VEHICLE_ON_GROUND_PROPERLY, v, 5f);
            if (locked) Function.Call(Hash.SET_VEHICLE_DOORS_LOCKED, v, 2);   // work trucks stay put (the player can still break in)
            return v;
        }

        private static void Drop(List<Entity> list)
        {
            foreach (Entity e in list)
                if (e != null && e.Exists()) { e.IsPersistent = false; e.Delete(); }
            list.Clear();
        }

        private static float Ground(Vector3 p)
        {
            float z;
            return World.GetGroundHeight(p + new Vector3(0f, 0f, 4f), out z, GetGroundHeightMode.Normal) ? z : p.Z;
        }

        // GTA heading: 0 = north, counter-clockwise. Forward (-sin, cos), right (cos, sin).
        private static Vector3 Fwd(float h) { double r = h * Math.PI / 180.0; return new Vector3((float)-Math.Sin(r), (float)Math.Cos(r), 0f); }
        private static Vector3 Right(float h) { double r = h * Math.PI / 180.0; return new Vector3((float)Math.Cos(r), (float)Math.Sin(r), 0f); }

        private static float Flat(Vector3 a, Vector3 b) { float dx = a.X - b.X, dy = a.Y - b.Y; return (float)Math.Sqrt(dx * dx + dy * dy); }

        private static string Zone(Vector3 p) { return Function.Call<string>(Hash.GET_NAME_OF_ZONE, p.X, p.Y, p.Z); }

        private static void Log(string line)
        {
            try
            {
                FileInfo fi = new FileInfo(LogPath);
                if (fi.Exists && fi.Length > 1024 * 1024) File.Delete(LogPath);
                File.AppendAllText(LogPath, DateTime.Now.ToString("HH:mm:ss", Inv) + " " + line + Environment.NewLine);
            }
            catch { }
        }
    }
}

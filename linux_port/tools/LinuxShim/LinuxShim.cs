using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace LinuxPort
{
    // Called from the catch blocks that TRPatcher wraps around Android/JNI-touching methods.
    public static class Log
    {
        private static readonly Dictionary<string, bool> seen = new Dictionary<string, bool>();

        public static void Swallowed(Exception e, string where)
        {
            if (seen.ContainsKey(where))
            {
                return;
            }
            seen[where] = true;
            Debug.LogWarning("[LinuxPort] suppressed " + e.GetType().Name + " in " + where + ": " + e.Message);
        }
    }

    // Per-frame hook injected at the top of GameController.Update (runs in menus and in runs).
    public static class Runtime
    {
        // TR_DEBUG=1: trace input/prefs into the perf log and allow tools/monitor.py to attach gdb on a freeze.
        public static readonly bool Debug_ = Environment.GetEnvironmentVariable("TR_DEBUG") == "1";
        public static readonly bool TraceInput = Debug_ || Environment.GetEnvironmentVariable("TR_TRACE_INPUT") == "1";

        private static bool started;

        public static void Tick()
        {
            if (!started)
            {
                started = true;
                Perf.Start();
                FrameRate.Apply();
                Audio.Apply();
                if (Debug_)
                {
                    Diag.AllowDebuggerAttach();
                }
                Perf.Event("prefs at start: ShowTutorial=" + (PlayerPrefs.HasKey("ShowTutorial") ? PlayerPrefs.GetInt("ShowTutorial").ToString() : "<missing>")
                    + " countAppLaunch=" + PlayerPrefs.GetInt("countAppLaunch", -99));
                Debug.Log("[LinuxPort] runtime started; online=" + Net.Online + " invertScroll=" + InputAxis.InvertScroll + " muted=" + Audio.Muted);
            }
            Perf.Frame();
            if (Time.realtimeSinceStartup >= nextUiCheck)
            {
                nextUiCheck = Time.realtimeSinceStartup + 2f;
                DisableNguiEnterSubmit();
            }
            if (TraceInput && (Input.anyKeyDown || Input.GetMouseButtonDown(0) || Input.GetAxis("Mouse ScrollWheel") != 0f))
            {
                TraceKeys();
            }
            if (Input.GetKeyDown(KeyCode.F8))
            {
                InputAxis.ToggleScroll();
            }
            if (Input.GetKeyDown(KeyCode.M))
            {
                Audio.ToggleMute();
            }
            if (Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.P))
            {
                PauseToggle();
            }
            if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))
            {
                SaveMe();
            }
            Prefs.Flush(false);
        }

        private static float nextUiCheck;

        // NGUI re-"clicks" its last-selected widget on Return; on desktop that re-presses stale buttons.
        // Return is reserved for Save Me (text fields handle Enter through UIInput separately).
        private static void DisableNguiEnterSubmit()
        {
            foreach (UICamera cam in UnityEngine.Object.FindObjectsOfType<UICamera>())
            {
                if (cam.submitKey0 == KeyCode.Return)
                {
                    cam.submitKey0 = KeyCode.None;
                }
            }
        }

        // Enter = tap the gem ("Save Me") button, only while the resurrect prompt is offered.
        private static void SaveMe()
        {
            UIManagerOz ui = UIManagerOz.SharedInstance;
            ResurrectMenu rm = ui != null && ui.inGameVC != null ? ui.inGameVC.resurrectMenu : null;
            if (rm == null || rm.resurrectMenu == null || rm.chooseToResurrect || !rm.resurrectMenu.gameObject.activeInHierarchy)
            {
                return;
            }
            Transform gem = rm.resurrectMenu.Find("GemButton");
            if (gem == null || !gem.gameObject.activeInHierarchy)
            {
                return;
            }
            Perf.Event("action save-me");
            rm.OnGemButtonClicked();
        }

        // Same paths as the on-screen pause button / resume button (pause menu, countdown, audio fade).
        private static void PauseToggle()
        {
            GameController gc = GameController.SharedInstance;
            UIManagerOz ui = UIManagerOz.SharedInstance;
            if (gc == null || ui == null || ui.inGameVC == null)
            {
                return;
            }
            UIInGameViewControllerOz vc = ui.inGameVC;
            if (gc.IsPaused)
            {
                if (vc.pauseMenu != null && vc.pauseMenu.UnPauseButton != null && vc.pauseMenu.UnPauseButton.activeInHierarchy)
                {
                    Perf.Event("action resume");
                    vc.OnUnPaused();
                }
            }
            else if (gc.IsGameStarted && !gc.IsGameOver && !gc.IsIntroScene && !gc.IsInCountdown && Time.timeScale != 0f)
            {
                Perf.Event("action pause");
                vc.OnPause();
            }
        }

        private static void TraceKeys()
        {
            if (Input.anyKeyDown)
            {
                foreach (KeyCode k in Enum.GetValues(typeof(KeyCode)))
                {
                    if (Input.GetKeyDown(k))
                    {
                        Perf.Event("key " + k);
                    }
                }
            }
            float wheel = Input.GetAxis("Mouse ScrollWheel");
            if (wheel != 0f)
            {
                Perf.Event("scroll " + wheel.ToString("F2") + (InputAxis.InvertScroll ? " (inverted)" : ""));
            }
        }
    }

    // M toggles all game audio (global listener volume); the choice is persisted.
    public static class Audio
    {
        private const string PrefKey = "LinuxPort.Muted";

        public static bool Muted
        {
            get { return PlayerPrefs.GetInt(PrefKey, 0) == 1; }
        }

        public static void Apply()
        {
            AudioListener.volume = Muted ? 0f : 1f;
        }

        public static void ToggleMute()
        {
            PlayerPrefs.SetInt(PrefKey, Muted ? 0 : 1);
            Prefs.Save();
            Apply();
            Perf.Event("action " + (Muted ? "mute" : "unmute"));
            Debug.Log("[LinuxPort] audio " + (Muted ? "muted" : "unmuted"));
        }
    }

    // Freeze diagnostics. Yama ptrace_scope=1 only lets ancestors attach; PR_SET_PTRACER_ANY lets
    // tools/monitor.py attach gdb to this process when it detects a stalled main thread.
    public static class Diag
    {
        private const int PR_SET_PTRACER = 0x59616d61;

        [System.Runtime.InteropServices.DllImport("libc.so.6")]
        private static extern int prctl(int option, IntPtr arg2, IntPtr arg3, IntPtr arg4, IntPtr arg5);

        public static void AllowDebuggerAttach()
        {
            try
            {
                int r = prctl(PR_SET_PTRACER, new IntPtr(-1), IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                Perf.Event("diag ptracer-any=" + (r == 0 ? "ok" : "failed"));
            }
            catch (Exception e)
            {
                Perf.Event("diag ptracer failed: " + e.Message);
            }
        }
    }

    // Opt-in frame-rate control. Default (TR_FPS unset) leaves the game's own settings untouched.
    //   TR_FPS=120    vsync off, hard cap at 120 FPS (any number > 0)
    //   TR_FPS=vsync  vsync on, no cap: the frame rate follows the display refresh rate
    // Gameplay is Time.deltaTime-driven and physics stays on the fixed 50 Hz step; fixedDeltaTime is never touched.
    public static class FrameRate
    {
        public static void Apply()
        {
            // Always log what the game itself chose, so the log shows which limiter is active.
            string before = "targetFrameRate=" + Application.targetFrameRate
                + " vSyncCount=" + QualitySettings.vSyncCount
                + " display=" + Screen.currentResolution.refreshRate + "Hz";
            string after = "unchanged";
            string mode = Environment.GetEnvironmentVariable("TR_FPS");
            int fps;
            if (!string.IsNullOrEmpty(mode))
            {
                if (mode == "vsync")
                {
                    QualitySettings.vSyncCount = 1;
                    Application.targetFrameRate = -1;
                    after = "vsync on, no cap";
                }
                else if (int.TryParse(mode, out fps) && fps > 0)
                {
                    QualitySettings.vSyncCount = 0;
                    Application.targetFrameRate = fps;
                    after = "vsync off, cap " + fps;
                }
                else
                {
                    after = "ignored invalid TR_FPS=" + mode;
                }
            }
            string line = "[LinuxPort] frame rate: " + before + " -> " + after;
            Debug.Log(line);
            Perf.Event(line);
        }
    }

    // Frame-time / memory / thread health log: ~/.config/unity3d/Disney/TempleRunOz/linuxport_perf.log
    public static class Perf
    {
        private const float Window = 2f;

        private static StreamWriter writer;
        private static float windowStart;
        private static int frames;
        private static float worst;
        private static int over20;
        private static int over33;
        private static int over50;
        private static int over100;
        private static int lastGc;

        public static void Start()
        {
            if (Environment.GetEnvironmentVariable("TR_PERF") == "0")
            {
                return;
            }
            try
            {
                string path = Path.Combine(Application.persistentDataPath, "linuxport_perf.log");
                writer = new StreamWriter(path, false);
                writer.AutoFlush = true;
                writer.WriteLine("# t fps worst_ms f>20ms f>33ms f>50ms f>100ms monoMB gcs threads scene");
            }
            catch (Exception e)
            {
                Debug.LogWarning("[LinuxPort] perf log disabled: " + e.Message);
            }
            windowStart = Time.realtimeSinceStartup;
            lastGc = GC.CollectionCount(0);
        }

        public static void Frame()
        {
            if (writer == null)
            {
                return;
            }
            float dt = Time.unscaledDeltaTime * 1000f;
            frames++;
            if (dt > worst) worst = dt;
            if (dt > 20f) over20++;
            if (dt > 33.4f) over33++;
            if (dt > 50f) over50++;
            if (dt > 100f) over100++;
            float now = Time.realtimeSinceStartup;
            if (now - windowStart < Window)
            {
                return;
            }
            int gc = GC.CollectionCount(0);
            string scene = "menu";
            GameController gc0 = GameController.SharedInstance;
            if (gc0 != null)
            {
                scene = gc0.IsIntroScene ? "intro" : gc0.IsPaused ? "paused" : gc0.IsGameOver ? "gameover" : "run";
            }
            writer.WriteLine(string.Format("{0:F1} {1:F1} {2:F1} {3} {4} {5} {6} {7:F1} {8} {9} {10}",
                now, frames / (now - windowStart), worst, over20, over33, over50, over100,
                GC.GetTotalMemory(false) / 1048576f, gc - lastGc, ThreadCount(), scene));
            lastGc = gc;
            windowStart = now;
            frames = 0;
            worst = 0f;
            over20 = over33 = over50 = over100 = 0;
        }

        public static void Event(string what)
        {
            if (writer != null)
            {
                writer.WriteLine(string.Format("{0:F2} EVENT {1}", Time.realtimeSinceStartup, what));
            }
        }

        private static int ThreadCount()
        {
            try
            {
                return Directory.GetDirectories("/proc/self/task").Length;
            }
            catch
            {
                return -1;
            }
        }
    }

    // PlayerPrefs are only written on a clean quit on Linux; Android commits every change.
    // All game PlayerPrefs writes are routed here and flushed to disk shortly after.
    public static class Prefs
    {
        private static bool dirty;
        private static float dirtySince;

        private static void Mark()
        {
            if (!dirty)
            {
                dirty = true;
                dirtySince = Time.realtimeSinceStartup;
            }
        }

        public static void Flush(bool force)
        {
            if (dirty && (force || Time.realtimeSinceStartup - dirtySince > 1f))
            {
                dirty = false;
                PlayerPrefs.Save();
            }
        }

        private static void Trace(string what)
        {
            if (Runtime.TraceInput)
            {
                Perf.Event("prefs " + what);
            }
        }

        public static void SetInt(string key, int value) { Trace("set " + key + "=" + value); PlayerPrefs.SetInt(key, value); Mark(); }

        public static void SetFloat(string key, float value) { Trace("set " + key + "=" + value); PlayerPrefs.SetFloat(key, value); Mark(); }

        public static void SetString(string key, string value) { Trace("set " + key); PlayerPrefs.SetString(key, value); Mark(); }

        public static void DeleteKey(string key) { Trace("delete " + key); PlayerPrefs.DeleteKey(key); Mark(); }

        public static void DeleteAll() { Trace("DELETE ALL"); PlayerPrefs.DeleteAll(); Mark(); }

        public static void Save() { dirty = false; PlayerPrefs.Save(); }
    }

    // The game's backends (Disney/Tapulous, Kochava, BlueKai, HockeyApp, MoPub, Facebook) are gone.
    // Unity 5.3's curl/OpenSSL WWW races in SSL_CTX_new under many concurrent HTTPS requests and
    // aborts, so http(s) requests are answered locally with an immediate error. TR_ONLINE=1 disables this.
    public static class Net
    {
        public static readonly bool Online = Environment.GetEnvironmentVariable("TR_ONLINE") == "1";

        // Used by TRPatcher as an early-return guard for SDKs that only retry dead endpoints.
        public static bool Offline()
        {
            return !Online;
        }

        private const string OfflineUrl = "file:///nonexistent/linuxport-offline";
        private static readonly Dictionary<string, bool> loggedHosts = new Dictionary<string, bool>();

        private static bool Block(string url)
        {
            if (Online || url == null)
            {
                return false;
            }
            string lower = url.ToLower();
            if (!lower.StartsWith("http:") && !lower.StartsWith("https:"))
            {
                return false;
            }
            string host = url;
            int start = url.IndexOf("://");
            if (start >= 0)
            {
                int end = url.IndexOf('/', start + 3);
                host = end > 0 ? url.Substring(start + 3, end - start - 3) : url.Substring(start + 3);
            }
            if (!loggedHosts.ContainsKey(host))
            {
                loggedHosts[host] = true;
                Debug.Log("[LinuxPort] offline: blocked requests to " + host);
            }
            Perf.Event("net-blocked " + host);
            return true;
        }

        public static WWW Create(string url)
        {
            return new WWW(Block(url) ? OfflineUrl : url);
        }

        public static WWW Create(string url, WWWForm form)
        {
            return Block(url) ? new WWW(OfflineUrl) : new WWW(url, form);
        }

        public static WWW Create(string url, byte[] postData)
        {
            return Block(url) ? new WWW(OfflineUrl) : new WWW(url, postData);
        }


        public static WWW Create(string url, byte[] postData, Dictionary<string, string> headers)
        {
            return Block(url) ? new WWW(OfflineUrl) : new WWW(url, postData, headers);
        }

        public static WWW LoadFromCacheOrDownload(string url, int version)
        {
            return Block(url) ? new WWW(OfflineUrl) : WWW.LoadFromCacheOrDownload(url, version);
        }

        public static WWW LoadFromCacheOrDownload(string url, int version, uint crc)
        {
            return Block(url) ? new WWW(OfflineUrl) : WWW.LoadFromCacheOrDownload(url, version, crc);
        }
    }

    // NGUI reads the wheel through Input.GetAxis. Touchpads with natural scrolling and mice without it
    // report opposite wheel directions, so the menu scroll direction is switchable (F8, persisted).
    public static class InputAxis
    {
        private const string PrefKey = "LinuxPort.InvertScroll";
        private static int invert = -1;

        public static bool InvertScroll
        {
            get
            {
                if (invert < 0)
                {
                    string env = Environment.GetEnvironmentVariable("TR_INVERT_SCROLL");
                    invert = env == "0" ? 0 : env == "1" ? 1 : PlayerPrefs.GetInt(PrefKey, 1);
                }
                return invert == 1;
            }
        }

        public static void ToggleScroll()
        {
            invert = InvertScroll ? 0 : 1;
            PlayerPrefs.SetInt(PrefKey, invert);
            Prefs.Save();
            Perf.Event("scroll invert -> " + InvertScroll);
            Debug.Log("[LinuxPort] scroll invert = " + InvertScroll);
        }

        public static float GetAxis(string name)
        {
            float v = Input.GetAxis(name);
            return name == "Mouse ScrollWheel" && InvertScroll ? -v : v;
        }
    }

    // Keyboard bridge layered on top of the game's TouchInput (mouse swipes keep working).
    //   Left / Right    turn         W / Up    jump        S / Down   slide
    //   A / D (hold)    tilt         F         use power
    //   Space / P (pause toggle), M (mute) and F8 (scroll direction) are handled in Runtime.Tick.
    public static class KeyboardInput
    {
        private const float TiltSpeed = 4f;
        private const float TiltRecovery = 6f;

        private static float tilt;

        public static float AfterTouchUpdate(float result, TouchInput input, bool isIntroScene)
        {
            GameController gc = input.TheGameController;
            if (isIntroScene || gc == null || gc.IsPaused || gc.IsGameOver || Time.timeScale == 0f)
            {
                return result;
            }
            if (Input.GetKeyDown(KeyCode.W) || Input.GetKeyDown(KeyCode.UpArrow))
            {
                input.ShouldJump = true;
                input.TimeSinceShouldJump = 0f;
                Trace("jump");
            }
            if (Input.GetKeyDown(KeyCode.S) || Input.GetKeyDown(KeyCode.DownArrow))
            {
                input.ShouldSlide = true;
                input.TimeSinceShouldSlide = 0f;
                Trace("slide");
            }
            if (Input.GetKeyDown(KeyCode.RightArrow))
            {
                result = Turn(input, true, result);
            }
            if (Input.GetKeyDown(KeyCode.LeftArrow))
            {
                result = Turn(input, false, result);
            }
            if (Input.GetKeyDown(KeyCode.F))
            {
                Trace("power");
                gc.UsePower();
            }
            return result;
        }

        private static void Trace(string action)
        {
            if (Runtime.TraceInput)
            {
                Perf.Event("action " + action);
            }
        }

        // Mirrors the game's own PCInput turn handling (early turns stumble).
        private static float Turn(TouchInput input, bool right, float result)
        {
            Trace(right ? "turn right" : "turn left");
            GamePlayer player = GamePlayer.SharedInstance;
            TrackPiece piece = player != null ? player.OnTrackPiece : null;
            if (piece == null)
            {
                return result;
            }
            if (right)
            {
                input.ShouldTurnRight = true;
            }
            else
            {
                input.ShouldTurnLeft = true;
            }
            input.TimeSinceShouldTurn = 0f;
            if (!player.canIgnoreStumble() && !piece.CloseEnoughToTurn(player.CachedTransform.position))
            {
                player.Stumble(0.05f, true);
                if (player.StumbleKillTimer > player.DeathByMonkeyTime)
                {
                    result = right ? 1f : -1f;
                }
            }
            return result;
        }

        // Replaces TouchInput.getAccelerometerForceX: device tilt if present, else A / D.
        public static float TiltX(TouchInput input)
        {
            Vector3 acc = Input.acceleration;
            if (acc.sqrMagnitude > 0.0001f)
            {
                input.accelerometerNormalized = acc.normalized;
                return -input.accelerometerNormalized.x;
            }
            float dt = Time.deltaTime;
            bool left = Input.GetKey(KeyCode.A);
            bool right = Input.GetKey(KeyCode.D);
            if (left && !right)
            {
                tilt = Mathf.Min(1f, tilt + TiltSpeed * dt);
            }
            else if (right && !left)
            {
                tilt = Mathf.Max(-1f, tilt - TiltSpeed * dt);
            }
            else
            {
                tilt = Mathf.MoveTowards(tilt, 0f, TiltRecovery * dt);
            }
            return tilt;
        }
    }
}

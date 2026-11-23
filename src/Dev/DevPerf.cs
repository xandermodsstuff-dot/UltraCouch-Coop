using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using UnityEngine;
using UnityEngine.LowLevel;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Test bridge frame timing: where each frame's time goes. A timestamp goes between every step of Unity's player
    /// loop (physics, scripts, canvases, rendering, waiting for the GPU), each camera's draw is timed from its cull to
    /// its last draw, and the mod's own per-frame work is timed by section. Only installed while a test asks for it.
    /// </summary>
    internal static class DevPerf
    {
        /// <summary>True while timing; the mod's per-frame sections check this before timing themselves.</summary>
        public static bool On { get; private set; }

        private static PlayerLoopSystem original;
        private static string[] stepNames = new string[0];
        private static long[] stepTicks = new long[0];
        private static long lastMark;
        private static long frameStart;
        private static int frames;
        private static readonly List<float> FrameMs = new List<float>(20000);
        private static readonly Dictionary<string, long> CameraTicks = new Dictionary<string, long>();
        private static readonly Dictionary<Camera, long> CameraStart = new Dictionary<Camera, long>();
        private static readonly Dictionary<Camera, string> CameraNames = new Dictionary<Camera, string>();
        private static readonly Dictionary<string, long> SectionTicks = new Dictionary<string, long>();
        private static long monoLast;
        private static long monoAllocated;
        private static int gcAtStart;
        private static long switchesAtStart;
        private static int callsAtStart;
        private static readonly FrameTiming[] Timings = new FrameTiming[1];
        private static double gpuMs;
        private static int gpuFrames;
        private static int savedFrameRate = int.MinValue;
        private static int savedVSync;

        public static long Now => Stopwatch.GetTimestamp();

        /// <summary>Adds the time since <paramref name="since"/> to a named section and moves it on.</summary>
        public static void Lap(ref long since, string section)
        {
            long now = Stopwatch.GetTimestamp();
            SectionTicks.TryGetValue(section, out long total);
            SectionTicks[section] = total + now - since;
            since = now;
        }

        public static void Register()
        {
            // warmup: the ahead-of-time wrapping of spawnable types (ContextWarmUp): queued, done, time spent, and
            // types still wrapped mid-level after it finished.
            DevBridge.Register("warmup", args => ContextWarmUp.Describe());
            DevBridge.Register("perf", args =>
            {
                // perf start|read [n]|stop|uncap|cap: frame timing (see the class comment). uncap lifts the frame
                // cap and vsync for this run only (the game's settings aren't touched); cap puts them back.
                switch (args.Length > 0 ? args[0] : "read")
                {
                    case "start":
                        Start();
                        return "timing";
                    case "stop":
                        Stop();
                        return "stopped";
                    case "bench":
                        return Bench();
                    case "uncap":
                        if (savedFrameRate == int.MinValue)
                        {
                            savedFrameRate = Application.targetFrameRate;
                            savedVSync = QualitySettings.vSyncCount;
                        }
                        Application.targetFrameRate = -1;
                        QualitySettings.vSyncCount = 0;
                        return new { was = savedFrameRate, vsync = savedVSync };
                    case "cap":
                        if (savedFrameRate != int.MinValue)
                        {
                            Application.targetFrameRate = savedFrameRate;
                            QualitySettings.vSyncCount = savedVSync;
                            savedFrameRate = int.MinValue;
                        }
                        return new { Application.targetFrameRate, QualitySettings.vSyncCount };
                    default:
                        return Read(args.Length > 1 ? int.Parse(args[1]) : 12);
                }
            });
        }

        private static void Start()
        {
            Stop();
            original = PlayerLoop.GetCurrentPlayerLoop();
            PlayerLoopSystem loop = original;
            List<string> names = new List<string>();
            PlayerLoopSystem[] phases = (PlayerLoopSystem[])loop.subSystemList.Clone();
            for (int p = 0; p < phases.Length; p++)
            {
                PlayerLoopSystem[] steps = phases[p].subSystemList ?? new PlayerLoopSystem[0];
                List<PlayerLoopSystem> timed = new List<PlayerLoopSystem>();
                bool first = p == 0;
                timed.Add(Marker(first ? -2 : -1));
                for (int s = 0; s < steps.Length; s++)
                {
                    timed.Add(steps[s]);
                    timed.Add(Marker(names.Count));
                    names.Add(phases[p].type.Name + "." + (steps[s].type != null ? steps[s].type.Name : "?"));
                }
                phases[p].subSystemList = timed.ToArray();
            }
            loop.subSystemList = phases;
            stepNames = names.ToArray();
            stepTicks = new long[stepNames.Length];
            PlayerLoop.SetPlayerLoop(loop);
            Camera.onPreCull += OnPreCull;
            Camera.onPostRender += OnPostRender;
            Reset();
            On = true;
        }

        private static void Stop()
        {
            if (!On)
            {
                return;
            }
            PlayerLoop.SetPlayerLoop(original);
            Camera.onPreCull -= OnPreCull;
            Camera.onPostRender -= OnPostRender;
            On = false;
        }

        private static void Reset()
        {
            Array.Clear(stepTicks, 0, stepTicks.Length);
            frames = 0;
            frameStart = 0;
            FrameMs.Clear();
            CameraTicks.Clear();
            CameraStart.Clear();
            SectionTicks.Clear();
            monoLast = UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong();
            monoAllocated = 0;
            gcAtStart = GC.CollectionCount(0);
            switchesAtStart = PlayerContext.SwitchCount;
            callsAtStart = ContextPatcher.Calls;
            gpuMs = 0;
            gpuFrames = 0;
        }

        /// <summary>A loop step that stamps the time: -2 starts a frame, -1 starts a phase, n ends step n.</summary>
        private static PlayerLoopSystem Marker(int index)
        {
            return new PlayerLoopSystem
            {
                type = typeof(DevPerf),
                updateDelegate = () => Mark(index),
            };
        }

        private static void Mark(int index)
        {
            long now = Stopwatch.GetTimestamp();
            if (index >= 0)
            {
                stepTicks[index] += now - lastMark;
            }
            else if (index == -2)
            {
                if (frameStart != 0)
                {
                    frames++;
                    FrameMs.Add((float)((now - frameStart) * 1000.0 / Stopwatch.Frequency));
                    long mono = UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong();
                    if (mono > monoLast)
                    {
                        monoAllocated += mono - monoLast;
                    }
                    monoLast = mono;
                }
                frameStart = now;
                // GPU time per frame, where the game has frame timing switched on.
                FrameTimingManager.CaptureFrameTimings();
                if (FrameTimingManager.GetLatestTimings(1, Timings) > 0 && Timings[0].gpuFrameTime > 0)
                {
                    gpuMs += Timings[0].gpuFrameTime;
                    gpuFrames++;
                }
            }
            lastMark = Stopwatch.GetTimestamp();
        }

        private static void OnPreCull(Camera cam)
        {
            CameraStart[cam] = Stopwatch.GetTimestamp();
        }

        private static void OnPostRender(Camera cam)
        {
            if (CameraStart.TryGetValue(cam, out long start))
            {
                // Named once per camera, so timing makes no garbage of its own.
                if (!CameraNames.TryGetValue(cam, out string name))
                {
                    name = Dump.PathOf(cam.transform) + (Owners.BodyOf(cam) >= 0 ? " (P" + (Owners.BodyOf(cam) + 1) + ")" : "");
                    CameraNames[cam] = name;
                }
                CameraTicks.TryGetValue(name, out long total);
                CameraTicks[name] = total + Stopwatch.GetTimestamp() - start;
                CameraStart.Remove(cam);
            }
        }

        private delegate void PrefixCall(Component instance, out int state);

        /// <summary>What one wrapped call costs the mod (its prefix and finalizer), on one of player 2's components.</summary>
        private static object Bench()
        {
            PlayerRig rig = SplitSession.Current?.P2 ?? throw new InvalidOperationException("not split");
            PrefixCall prefix = HarmonyLib.AccessTools.MethodDelegate<PrefixCall>(HarmonyLib.AccessTools.Method(typeof(ContextPatcher), "Prefix"));
            Component target = rig.Movement;
            const int n = 200000;
            long start = Stopwatch.GetTimestamp();
            for (int i = 0; i < n; i++)
            {
                prefix(target, out int state);
                ContextPatcher.Finalizer(null, state);
            }
            double ns = (Stopwatch.GetTimestamp() - start) * 1e9 / Stopwatch.Frequency / n;
            start = Stopwatch.GetTimestamp();
            int sum = 0;
            for (int i = 0; i < n; i++)
            {
                sum += target.GetInstanceID();
            }
            double idNs = (Stopwatch.GetTimestamp() - start) * 1e9 / Stopwatch.Frequency / n;
            start = Stopwatch.GetTimestamp();
            for (int i = 0; i < n; i++)
            {
                sum += target == null ? 1 : 0;
            }
            double nullNs = (Stopwatch.GetTimestamp() - start) * 1e9 / Stopwatch.Frequency / n;
            return new { prefixAndFinalizerNs = Math.Round(ns, 1), getInstanceIdNs = Math.Round(idNs, 1), unityNullCheckNs = Math.Round(nullNs, 1), sum };
        }

        private static object Read(int top)
        {
            if (!On || frames == 0)
            {
                return "not timing (perf start), or no frames yet";
            }
            double perFrame = 1000.0 / Stopwatch.Frequency / frames;
            List<float> sorted = FrameMs.OrderBy(f => f).ToList();
            float Pct(float q) => sorted[Math.Min(sorted.Count - 1, (int)(q * sorted.Count))];
            Dictionary<string, double> phases = new Dictionary<string, double>();
            for (int i = 0; i < stepNames.Length; i++)
            {
                string phase = stepNames[i].Substring(0, stepNames[i].IndexOf('.'));
                phases.TryGetValue(phase, out double total);
                phases[phase] = total + stepTicks[i] * perFrame;
            }
            object result = new
            {
                frames,
                fps = Math.Round(1000.0 / sorted.Average(), 1),
                ms = new { avg = Math.Round(sorted.Average(), 2), p50 = Pct(0.5f), p95 = Pct(0.95f), p99 = Pct(0.99f), max = sorted[sorted.Count - 1] },
                phases = phases.OrderByDescending(p => p.Value).Select(p => $"{p.Key} {p.Value:F2}").ToArray(),
                steps = stepNames.Select((n, i) => new { n, ms = stepTicks[i] * perFrame }).OrderByDescending(s => s.ms).Take(top)
                    .Select(s => $"{s.n} {s.ms:F2}").ToArray(),
                cameras = CameraTicks.OrderByDescending(c => c.Value).Select(c => $"{c.Key} {c.Value * perFrame:F2}").ToArray(),
                mod = SectionTicks.OrderByDescending(c => c.Value).Select(c => $"{c.Key} {c.Value * perFrame:F3}").ToArray(),
                gcCollections = GC.CollectionCount(0) - gcAtStart,
                allocKBPerFrame = Math.Round(monoAllocated / 1024.0 / frames, 1),
                switchesPerFrame = (PlayerContext.SwitchCount - switchesAtStart) / frames,
                wrappedCallsPerFrame = (ContextPatcher.Calls - callsAtStart) / frames,
                gpuMs = gpuFrames > 0 ? Math.Round(gpuMs / gpuFrames, 2) : -1,
                Application.targetFrameRate,
                QualitySettings.vSyncCount,
                screen = Screen.width + "x" + Screen.height,
            };
            Reset();
            return result;
        }
    }
}

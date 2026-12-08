using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.LowLevel;
using UnityEngine.PlayerLoop;
using UnityEngine.SceneManagement;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Sanne.EventBus
{

    public static class EventBusDriver
    {
        private struct PhaseEntry
        {
            public int        Phase;
            public int        Seq;
            public Func<bool> Flush;
        }

        private static readonly List<PhaseEntry>[] _sites =
        {
            new List<PhaseEntry>(8),
            new List<PhaseEntry>(8),
            new List<PhaseEntry>(8),
            new List<PhaseEntry>(8),
        };
        private static readonly bool[] _dirty = new bool[4];
        private static int _seq;

        private static readonly List<Action> _initializers = new List<Action>(8);
        private static readonly List<Action> _disposers    = new List<Action>(8);
        private static bool _initialized;

        private static readonly List<Action<List<string>>> _sweeps = new List<Action<List<string>>>(8);
        private static readonly List<string> _sweepReport = new List<string>(16);

        private static readonly Dictionary<int, ValueTuple<TickSite, string>> _phaseTicks =
            new Dictionary<int, ValueTuple<TickSite, string>>(16);
        private static readonly Dictionary<string, EventPipelineEntry[]> _manifests =
            new Dictionary<string, EventPipelineEntry[]>(4);

        public static bool IsShuttingDown { get; private set; }

        internal static int MainThreadId;

        public static IReadOnlyDictionary<string, EventPipelineEntry[]> Manifests => _manifests;

        public static void RegisterPhase(TickSite tick, int phase, Func<bool> flush)
        {
            if (flush == null) throw new ArgumentNullException(nameof(flush));
            _sites[(int)tick].Add(new PhaseEntry { Phase = phase, Seq = _seq++, Flush = flush });
            _dirty[(int)tick] = true;
        }

        public static void RegisterLifecycle(Action onInitialize, Action onDispose)
        {
            if (onInitialize != null)
            {
                _initializers.Add(onInitialize);

                if (_initialized) onInitialize();
            }
            if (onDispose != null) _disposers.Add(onDispose);
        }

        public static void RegisterSweep(Action<List<string>> sweep)
        {
            if (sweep == null) throw new ArgumentNullException(nameof(sweep));
            _sweeps.Add(sweep);
        }

        internal static bool UnregisterSweep(Action<List<string>> sweep) => _sweeps.Remove(sweep);

        public static int Sweep() => RunSweep("EventBusDriver.Sweep() was called");

        private static void OnSceneUnloaded(Scene scene)
            => RunSweep($"Scene '{scene.name}' was unloaded");

        private static int RunSweep(string context)
        {
            if (_sweeps.Count == 0 || IsShuttingDown) return 0;

            _sweepReport.Clear();
            for (int i = 0; i < _sweeps.Count; i++)
            {
                try { _sweeps[i](_sweepReport); }
                catch (Exception ex) { Debug.LogException(ex); }
            }

            int removed = _sweepReport.Count;
            if (removed == 0) return 0;

            _sweepReport.Sort(StringComparer.Ordinal);
            var sb = new StringBuilder("[Sanne] ").Append(context).Append(" and ").Append(removed);
            sb.Append(removed == 1 ? " listener was" : " listeners were");
            sb.Append(" still subscribed after being destroyed. The bus holds a strong reference, so it ");
            sb.Append("was keeping them alive and would have kept dispatching to them every frame — one ");
            sb.Append("more copy for every load/unload cycle. They have been detached, but the leak is in ");
            sb.Append("your code:");
            for (int i = 0; i < _sweepReport.Count; i++) sb.Append("\n           ").Append(_sweepReport[i]);
            sb.Append("\n         Unsubscribe where the owner's lifetime ends. If something else subscribed ");
            sb.Append("these on their behalf — a spawner or a registry — that call site cannot be checked at ");
            sb.Append("compile time: pass an EventScope to Subscribe and dispose it when the owner dies.");
            Debug.LogError(sb.ToString());

            return removed;
        }

        public static void RegisterPipeline(string assemblyName, EventPipelineEntry[] entries)
        {
            if (assemblyName == null) throw new ArgumentNullException(nameof(assemblyName));
            if (entries == null) throw new ArgumentNullException(nameof(entries));

            foreach (var e in entries)
            {
                if (_phaseTicks.TryGetValue(e.Phase, out var known))
                {
                    if (known.Item1 != e.Tick)
                        throw new InvalidOperationException(
                            $"[Sanne] Phase {e.Phase} runs at {known.Item1} according to assembly " +
                            $"'{known.Item2}', but assembly '{assemblyName}' declares it at {e.Tick}. " +
                            "A phase value maps to exactly one TickSite across the whole project — " +
                            "check the [EventPhaseSet] enums of these two assemblies.");
                }
                else
                {
                    _phaseTicks[e.Phase] = new ValueTuple<TickSite, string>(e.Tick, assemblyName);
                }
            }
            _manifests[assemblyName] = entries;
        }

        /// <summary>
        /// Drops one assembly's manifest and every phase→tick claim it made. Registration is otherwise
        /// permanent for the domain, which is correct for real assemblies (they register once at load)
        /// but leaves a test that registers a synthetic manifest polluting the registry for every test
        /// that runs after it — <see cref="Manifests"/> is what AssertNoListeners walks, and a synthetic
        /// entry names a type that cannot be resolved.
        /// </summary>
        internal static void UnregisterPipeline(string assemblyName)
        {
            if (assemblyName == null) throw new ArgumentNullException(nameof(assemblyName));
            if (!_manifests.Remove(assemblyName)) return;

            // Only release the phases this assembly actually owns — another assembly may legitimately
            // share the phase value, and it recorded itself as the owner first.
            var orphaned = new List<int>();
            foreach (var kv in _phaseTicks)
                if (kv.Value.Item2 == assemblyName) orphaned.Add(kv.Key);
            for (int i = 0; i < orphaned.Count; i++) _phaseTicks.Remove(orphaned[i]);
        }

        private static readonly ProfilerMarker[] _markers =
        {
            new ProfilerMarker("Sanne.Events.EarlyUpdate"),
            new ProfilerMarker("Sanne.Events.FixedUpdate"),
            new ProfilerMarker("Sanne.Events.Update"),
            new ProfilerMarker("Sanne.Events.LateUpdate"),
        };

        private static readonly Comparison<PhaseEntry> _byPhaseThenSeq = (a, b) =>
            a.Phase != b.Phase ? a.Phase.CompareTo(b.Phase) : a.Seq.CompareTo(b.Seq);

        private static void RunSite(int site)
        {
            var list = _sites[site];
            if (list.Count == 0) return;

            if (_dirty[site]) { list.Sort(_byPhaseThenSeq); _dirty[site] = false; }

            using (_markers[site].Auto())
            {
                for (int i = 0; i < list.Count; i++) list[i].Flush();
            }
        }

        private static readonly PlayerLoopSystem.UpdateFunction _runEarly = () => RunSite(0);
        private static readonly PlayerLoopSystem.UpdateFunction _runFixed = () => RunSite(1);
        private static readonly PlayerLoopSystem.UpdateFunction _runUpdate = () => RunSite(2);
        private static readonly PlayerLoopSystem.UpdateFunction _runLate = () => RunSite(3);

        private struct SanneEarlyUpdate { }
        private struct SanneFixedUpdate { }
        private struct SanneUpdate { }
        private struct SanneLateUpdate { }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetDomain()
        {
            MainThreadId   = Thread.CurrentThread.ManagedThreadId;
            IsShuttingDown = false;
            _initialized   = false;
            _seq           = 0;
            for (int i = 0; i < _sites.Length; i++) { _sites[i].Clear(); _dirty[i] = false; }
            _initializers.Clear();
            _disposers.Clear();
            _sweeps.Clear();
            _sweepReport.Clear();
            _phaseTicks.Clear();
            _manifests.Clear();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterAssembliesLoaded)]
        private static void Install()
        {
            MainThreadId = Thread.CurrentThread.ManagedThreadId;

            var root = PlayerLoop.GetCurrentPlayerLoop();
            RemoveOurNodes(ref root);

            bool ok = true;
            ok &= InsertChild(ref root, typeof(EarlyUpdate), Node(typeof(SanneEarlyUpdate), _runEarly), first: false);
            ok &= InsertAfter(ref root, typeof(FixedUpdate.ScriptRunBehaviourFixedUpdate), Node(typeof(SanneFixedUpdate), _runFixed));
            ok &= InsertAfter(ref root, typeof(Update.ScriptRunBehaviourUpdate), Node(typeof(SanneUpdate), _runUpdate));
            ok &= InsertChild(ref root, typeof(PostLateUpdate), Node(typeof(SanneLateUpdate), _runLate), first: true);

            if (!ok)
                throw new InvalidOperationException(
                    "[Sanne] Could not find the PlayerLoop anchors (EarlyUpdate / " +
                    "ScriptRunBehaviourFixedUpdate / ScriptRunBehaviourUpdate / PostLateUpdate). " +
                    "Another package may have replaced the default PlayerLoop structure.");

            PlayerLoop.SetPlayerLoop(root);

            Application.quitting -= ForceDispose;
            Application.quitting += ForceDispose;
            SceneManager.sceneUnloaded -= OnSceneUnloaded;
            SceneManager.sceneUnloaded += OnSceneUnloaded;
#if UNITY_EDITOR
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            AssemblyReloadEvents.beforeAssemblyReload -= ForceDispose;
            AssemblyReloadEvents.beforeAssemblyReload += ForceDispose;
#endif
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void RunInitializers()
        {
            InvokeInitializers();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            LogResolvedFrameOrder();
#endif
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private static void LogResolvedFrameOrder()
        {
            var root = PlayerLoop.GetCurrentPlayerLoop();
            var sb = new StringBuilder("[Sanne] Frame order, as the PlayerLoop actually resolved it:");

            AppendInjected(sb, root, typeof(EarlyUpdate));
            AppendInjected(sb, root, typeof(FixedUpdate));
            AppendInjected(sb, root, typeof(Update));
            AppendInjected(sb, root, typeof(PostLateUpdate));

            sb.Append("\n         Phases: ");
            if (_phaseTicks.Count == 0)
            {
                sb.Append("(none registered)");
            }
            else
            {
                var phases = new List<int>(_phaseTicks.Keys);
                phases.Sort();
                for (int i = 0; i < phases.Count; i++)
                {
                    if (i > 0) sb.Append(", ");
                    int phase = phases[i];
                    sb.Append(phase).Append('@').Append(_phaseTicks[phase].Item1);

                    var names = EventNamesOfPhase(phase);
                    if (names.Count > 0) sb.Append(" [").Append(string.Join(", ", names)).Append(']');
                }
            }

            sb.Append("\n         Anything listed before SanneUpdate at a site publishes into the same " +
                      "frame; anything after it lands next frame.");
            Debug.Log(sb.ToString());
        }

        private static List<string> EventNamesOfPhase(int phase)
        {
            var names = new List<string>();
            foreach (var manifest in _manifests)
                foreach (var entry in manifest.Value)
                    if (entry.Phase == phase) names.Add(entry.FacadeName);
            names.Sort(StringComparer.Ordinal);
            return names;
        }

        private static void AppendInjected(StringBuilder sb, PlayerLoopSystem root, Type parentType)
        {
            if (!TryFindNode(root, parentType, out var parent)) return;
            var subs = parent.subSystemList;
            if (subs == null) return;

            var injected = new List<string>();
            for (int i = 0; i < subs.Length; i++)
            {
                var t = subs[i].type;
                if (t == null || t.Namespace == "UnityEngine.PlayerLoop") continue;
                injected.Add(t.Name);
            }

            sb.Append("\n         ").Append(parentType.Name).Append(": ");
            sb.Append(injected.Count == 0 ? "(nothing injected)" : string.Join(" -> ", injected));
        }

        private static bool TryFindNode(PlayerLoopSystem sys, Type type, out PlayerLoopSystem found)
        {
            var subs = sys.subSystemList;
            if (subs != null)
            {
                for (int i = 0; i < subs.Length; i++)
                {
                    if (subs[i].type == type) { found = subs[i]; return true; }
                    if (TryFindNode(subs[i], type, out found)) return true;
                }
            }
            found = default;
            return false;
        }
#endif

        internal static bool HasRegistrations
        {
            get
            {
                for (int i = 0; i < _sites.Length; i++)
                    if (_sites[i].Count > 0) return true;
                return false;
            }
        }

        internal static void InvokeInitializers()
        {
            IsShuttingDown = false;
            _initialized   = true;
            for (int i = 0; i < _initializers.Count; i++) _initializers[i]();
        }

        internal static void InvokeDisposers()
        {
            for (int i = 0; i < _disposers.Count; i++)
            {
                try { _disposers[i](); }
                catch (Exception ex) { Debug.LogException(ex); }
            }
        }

        internal static void RunAllSites()
        {
            for (int i = 0; i < _sites.Length; i++) RunSite(i);
        }

        internal static void RunPhase(int phase)
        {
            for (int site = 0; site < _sites.Length; site++)
            {
                var list = _sites[site];
                if (list.Count == 0) continue;
                if (_dirty[site]) { list.Sort(_byPhaseThenSeq); _dirty[site] = false; }

                for (int i = 0; i < list.Count; i++)
                    if (list[i].Phase == phase) list[i].Flush();
            }
        }

#if UNITY_EDITOR
        private static void OnPlayModeChanged(PlayModeStateChange change)
        {
            if (change != PlayModeStateChange.ExitingPlayMode) return;

            ForceDispose();

            var root = PlayerLoop.GetCurrentPlayerLoop();
            RemoveOurNodes(ref root);
            PlayerLoop.SetPlayerLoop(root);

            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
        }
#endif

        private static void ForceDispose()
        {
            IsShuttingDown = true;

            for (int i = 0; i < _disposers.Count; i++)
            {
                try { _disposers[i](); }
                catch (Exception ex) { Debug.LogException(ex); }
            }

            _disposers.Clear();
            _initializers.Clear();
            _sweeps.Clear();
            _sweepReport.Clear();
            for (int i = 0; i < _sites.Length; i++) { _sites[i].Clear(); _dirty[i] = false; }
            _phaseTicks.Clear();
            _manifests.Clear();

            Application.quitting -= ForceDispose;
            SceneManager.sceneUnloaded -= OnSceneUnloaded;
#if UNITY_EDITOR
            AssemblyReloadEvents.beforeAssemblyReload -= ForceDispose;
#endif
        }

        private static PlayerLoopSystem Node(Type marker, PlayerLoopSystem.UpdateFunction fn)
            => new PlayerLoopSystem { type = marker, updateDelegate = fn };

        private static bool IsOurs(Type t)
            => t == typeof(SanneEarlyUpdate) || t == typeof(SanneFixedUpdate)
            || t == typeof(SanneUpdate)      || t == typeof(SanneLateUpdate);

        private static bool InsertAfter(ref PlayerLoopSystem parent, Type anchor, PlayerLoopSystem node)
        {
            var subs = parent.subSystemList;
            if (subs == null) return false;
            for (int i = 0; i < subs.Length; i++)
            {
                if (subs[i].type == anchor)
                {
                    var list = new List<PlayerLoopSystem>(subs);
                    list.Insert(i + 1, node);
                    parent.subSystemList = list.ToArray();
                    return true;
                }
                var child = subs[i];
                if (InsertAfter(ref child, anchor, node)) { subs[i] = child; return true; }
            }
            return false;
        }

        private static bool InsertChild(ref PlayerLoopSystem parent, Type parentType, PlayerLoopSystem node, bool first)
        {
            var subs = parent.subSystemList;
            if (subs == null) return false;
            for (int i = 0; i < subs.Length; i++)
            {
                if (subs[i].type == parentType)
                {
                    var target = subs[i];
                    var list = new List<PlayerLoopSystem>(target.subSystemList ?? Array.Empty<PlayerLoopSystem>());
                    if (first) list.Insert(0, node); else list.Add(node);
                    target.subSystemList = list.ToArray();
                    subs[i] = target;
                    return true;
                }
                var child = subs[i];
                if (InsertChild(ref child, parentType, node, first)) { subs[i] = child; return true; }
            }
            return false;
        }

        private static void RemoveOurNodes(ref PlayerLoopSystem sys)
        {
            var subs = sys.subSystemList;
            if (subs == null) return;

            var kept = new List<PlayerLoopSystem>(subs.Length);
            for (int i = 0; i < subs.Length; i++)
            {
                if (subs[i].type != null && IsOurs(subs[i].type)) continue;
                var child = subs[i];
                RemoveOurNodes(ref child);
                kept.Add(child);
            }
            sys.subSystemList = kept.ToArray();
        }
    }
}

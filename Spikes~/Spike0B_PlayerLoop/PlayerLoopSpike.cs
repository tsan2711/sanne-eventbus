using System.Collections;
using System.Collections.Generic;
using System.Text;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.LowLevel;
using UnityEngine.PlayerLoop;
using UnityEngine.TestTools;

public class PlayerLoopSpike
{

    static bool InsertAfter(ref PlayerLoopSystem parent, System.Type anchor, PlayerLoopSystem node)
        => Insert(ref parent, anchor, node, after: true);

    static bool InsertBefore(ref PlayerLoopSystem parent, System.Type anchor, PlayerLoopSystem node)
        => Insert(ref parent, anchor, node, after: false);

    static bool Insert(ref PlayerLoopSystem parent, System.Type anchor, PlayerLoopSystem node, bool after)
    {
        var subs = parent.subSystemList;
        if (subs == null) return false;
        for (int i = 0; i < subs.Length; i++)
        {
            if (subs[i].type == anchor)
            {
                var list = new List<PlayerLoopSystem>(subs);
                list.Insert(after ? i + 1 : i, node);
                parent.subSystemList = list.ToArray();
                return true;
            }
            var child = subs[i];
            if (Insert(ref child, anchor, node, after)) { subs[i] = child; return true; }
        }
        return false;
    }

    static bool InsertFirstChildOf(ref PlayerLoopSystem parent, System.Type parentType, PlayerLoopSystem node)
    {
        var subs = parent.subSystemList;
        if (subs == null) return false;
        for (int i = 0; i < subs.Length; i++)
        {
            if (subs[i].type == parentType)
            {
                var target = subs[i];
                var list = new List<PlayerLoopSystem>(target.subSystemList ?? new PlayerLoopSystem[0]);
                list.Insert(0, node);
                target.subSystemList = list.ToArray();
                subs[i] = target;
                return true;
            }
            var child = subs[i];
            if (InsertFirstChildOf(ref child, parentType, node)) { subs[i] = child; return true; }
        }
        return false;
    }

    static int CountNodes(PlayerLoopSystem s, System.Type marker)
    {
        int n = s.type == marker ? 1 : 0;
        if (s.subSystemList != null)
            foreach (var c in s.subSystemList) n += CountNodes(c, marker);
        return n;
    }

    struct SanneEarly { }
    struct SanneFixed { }
    struct SanneUpdate { }
    struct SanneLate { }

    static int _early, _fixed, _update, _late;
    static readonly List<string> _trace = new List<string>();
    static bool _tracing;

    static void Hook(string name, ref int counter)
    {
        counter++;
        if (_tracing) _trace.Add(name);
    }

    static void Install()
    {
        var root = PlayerLoop.GetCurrentPlayerLoop();
        InsertBefore(ref root, typeof(Update.ScriptRunBehaviourUpdate),
            new PlayerLoopSystem { type = typeof(SanneEarly), updateDelegate = () => Hook("early", ref _early) });
        InsertAfter(ref root, typeof(FixedUpdate.ScriptRunBehaviourFixedUpdate),
            new PlayerLoopSystem { type = typeof(SanneFixed), updateDelegate = () => Hook("fixed", ref _fixed) });
        InsertAfter(ref root, typeof(Update.ScriptRunBehaviourUpdate),
            new PlayerLoopSystem { type = typeof(SanneUpdate), updateDelegate = () => Hook("update", ref _update) });
        InsertFirstChildOf(ref root, typeof(PostLateUpdate),
            new PlayerLoopSystem { type = typeof(SanneLate), updateDelegate = () => Hook("late", ref _late) });
        PlayerLoop.SetPlayerLoop(root);
    }

    static void Uninstall()
    {
        var root = PlayerLoop.GetCurrentPlayerLoop();
        RemoveMarkers(ref root);
        PlayerLoop.SetPlayerLoop(root);
    }

    static bool IsMarker(System.Type t)
        => t == typeof(SanneEarly) || t == typeof(SanneFixed)
        || t == typeof(SanneUpdate) || t == typeof(SanneLate);

    static void RemoveMarkers(ref PlayerLoopSystem sys)
    {
        if (sys.subSystemList == null) return;
        var kept = new List<PlayerLoopSystem>(sys.subSystemList.Length);
        foreach (var child in sys.subSystemList)
        {
            if (child.type != null && IsMarker(child.type)) continue;
            var c = child;
            RemoveMarkers(ref c);
            kept.Add(c);
        }
        sys.subSystemList = kept.ToArray();
    }

    [TearDown] public void TearDown() { Uninstall(); _tracing = false; _trace.Clear(); }

    [UnityTest]
    public IEnumerator B1_InsertRemove_Repeated_DoesNotDriftTree()
    {
        for (int cycle = 0; cycle < 3; cycle++)
        {
            Install();
            var root = PlayerLoop.GetCurrentPlayerLoop();
            Assert.AreEqual(1, CountNodes(root, typeof(SanneEarly)), "cycle " + cycle + ": early node count");
            Assert.AreEqual(1, CountNodes(root, typeof(SanneFixed)), "cycle " + cycle + ": fixed node count");
            Assert.AreEqual(1, CountNodes(root, typeof(SanneUpdate)), "cycle " + cycle + ": update node count");
            Assert.AreEqual(1, CountNodes(root, typeof(SanneLate)), "cycle " + cycle + ": late node count");

            int e0 = _early;
            yield return null;
            Assert.Greater(_early, e0, "cycle " + cycle + ": node did not actually run");

            Uninstall();
            root = PlayerLoop.GetCurrentPlayerLoop();
            Assert.AreEqual(0, CountNodes(root, typeof(SanneEarly)), "cycle " + cycle + ": not removed");

            int e1 = _early;
            yield return null;
            Assert.AreEqual(e1, _early, "cycle " + cycle + ": node still running after removal");
        }
    }

    class LateWriter : MonoBehaviour
    {
        public static List<string> Sink;

        void LateUpdate() { if (_tracing && Sink != null) Sink.Add("user-lateupdate:" + name); }
    }

    [UnityTest]
    public IEnumerator B2_LateNode_RunsAfterEveryUserLateUpdate_SameFrame()
    {
        Install();
        var gos = new List<GameObject>();
        for (int i = 0; i < 3; i++)
        {
            var go = new GameObject("w" + i);
            go.AddComponent<LateWriter>();
            gos.Add(go);
        }
        LateWriter.Sink = _trace;

        yield return null;
        _trace.Clear();
        _tracing = true;
        yield return null;
        _tracing = false;
        LateWriter.Sink = null;

        var sb = new StringBuilder();
        foreach (var t in _trace) sb.Append(t).Append(" | ");

        int lastUser = _trace.FindLastIndex(s => s.StartsWith("user-lateupdate"));
        int ourLate = _trace.FindIndex(s => s == "late");
        Assert.GreaterOrEqual(lastUser, 0, "no user LateUpdate seen. trace=" + sb);
        Assert.GreaterOrEqual(ourLate, 0, "our late node did not run. trace=" + sb);
        Assert.Greater(ourLate, lastUser,
            "PostLateUpdate node ran BEFORE a user LateUpdate -> guarantee #3 impossible. trace=" + sb);

        foreach (var go in gos) Object.DestroyImmediate(go);
    }

    class FixedCounter : MonoBehaviour
    {
        public int Ticks;
        void FixedUpdate() { Ticks++; }
    }

    [UnityTest]
    public IEnumerator B3_FixedNode_RunsOncePerPhysicsTick()
    {
        Install();
        var go = new GameObject("fc");
        var fc = go.AddComponent<FixedCounter>();
        yield return null;

        fc.Ticks = 0; _fixed = 0;
        float until = Time.realtimeSinceStartup + 0.5f;
        int frames = 0;
        while (Time.realtimeSinceStartup < until) { frames++; yield return null; }

        Assert.Greater(fc.Ticks, 0, "physics never ticked at all (harness problem, not a loop problem)");
        Assert.AreEqual(fc.Ticks, _fixed,
            "fixed node ran " + _fixed + "x but MonoBehaviour.FixedUpdate ran " + fc.Ticks + "x");
        Assert.Less(_fixed, frames * 10, "sanity: node ran wildly more often than frames");
        Debug.Log("[spike 0.B.3] frames=" + frames + " physicsTicks=" + fc.Ticks + " sanneFixedNode=" + _fixed);
        Object.DestroyImmediate(go);
    }

#if UNITY_EDITOR
    [UnityTest]
    public IEnumerator B5_PauseAndStepFrame_DoNotSkewOrder()
    {
        Install();
        var go = new GameObject("stepper");
        go.AddComponent<LateWriter>();
        yield return null;
        yield return null;

        UnityEditor.EditorApplication.isPaused = true;

        int before = -1;

        int editorTicks = 0;
        bool stepped = false;
        bool captured = false;
        int lateWhilePaused = -1;
        UnityEditor.EditorApplication.CallbackFunction pump = null;
        pump = () =>
        {
            editorTicks++;
            if (editorTicks == 10) before = _late;
            if (editorTicks == 30) lateWhilePaused = _late;
            if (editorTicks == 40 && !stepped)
            {
                stepped = true;
                LateWriter.Sink = _trace;
                _trace.Clear();
                _tracing = true;
                UnityEditor.EditorApplication.Step();
            }

            if (editorTicks == 50 && stepped && !captured)
            {
                _tracing = false;
                captured = true;
            }
            if (editorTicks > 400)
            {
                _tracing = false;
                captured = true;
                UnityEditor.EditorApplication.update -= pump;
                UnityEditor.EditorApplication.isPaused = false;
            }
        };
        UnityEditor.EditorApplication.update += pump;

        float deadline = Time.realtimeSinceStartup + 20f;
        while (!captured && Time.realtimeSinceStartup < deadline)
            yield return new WaitForSecondsRealtime(0.05f);

        UnityEditor.EditorApplication.update -= pump;
        UnityEditor.EditorApplication.isPaused = false;
        _tracing = false;
        LateWriter.Sink = null;
        yield return null;

        Assert.AreEqual(before, lateWhilePaused,
            "our node kept running while the editor was paused (ran " + (lateWhilePaused - before) + " extra times)");

        var frames = new List<List<string>>();
        foreach (var entry in _trace)
        {
            if (entry == "early" || frames.Count == 0) frames.Add(new List<string>());
            frames[frames.Count - 1].Add(entry);
        }

        var counts = new Dictionary<string,int>();
        foreach (var e in _trace) { var k = e.StartsWith("user-lateupdate") ? "user-lateupdate" : e;
            counts[k] = counts.TryGetValue(k, out var v) ? v + 1 : 1; }
        var cs = new StringBuilder();
        foreach (var kv in counts) cs.Append(kv.Key).Append('=').Append(kv.Value).Append(' ');
        Debug.Log("[spike 0.B.5] traceLen=" + _trace.Count + " segments=" + frames.Count +
                  " counts: " + cs + " | head: " + string.Join(",", _trace.GetRange(0, Mathf.Min(12, _trace.Count))));

        int checkedFrames = 0;
        for (int f = 0; f < frames.Count; f++)
        {
            var fr = frames[f];
            int lastUser = fr.FindLastIndex(x => x.StartsWith("user-lateupdate"));
            int ourLate = fr.IndexOf("late");
            if (lastUser < 0 || ourLate < 0) continue;
            checkedFrames++;
            Assert.Greater(ourLate, lastUser,
                "frame " + f + ": our node ran before a user LateUpdate after step-frame");
        }
        Assert.Greater(checkedFrames, 0, "no complete frame captured around the step");

        Object.DestroyImmediate(go);
    }
#endif

    struct ForeignNode { }

    [UnityTest]
    public IEnumerator B4_ForeignNodeAdded_SurvivesOurInstall()
    {
        var root = PlayerLoop.GetCurrentPlayerLoop();
        InsertAfter(ref root, typeof(Update.ScriptRunBehaviourUpdate),
            new PlayerLoopSystem { type = typeof(ForeignNode), updateDelegate = () => { } });
        PlayerLoop.SetPlayerLoop(root);

        Install();
        yield return null;

        Assert.AreEqual(1, CountNodes(PlayerLoop.GetCurrentPlayerLoop(), typeof(ForeignNode)),
            "our install clobbered a third-party player loop node");
    }
}

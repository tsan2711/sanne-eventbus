#pragma warning disable 618
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace Sanne.EventBus.Editor
{
    public class EventBusWindow : EditorWindow
    {
        struct Row
        {
            public EventPipelineEntry Entry;
            public string Assembly;
            public int Listeners;
            public int Modifiers;
            public int Queued;
            public int LastFlush;
            public bool StatsAvailable;
        }

        readonly Dictionary<string, Type> _typeCache = new Dictionary<string, Type>();
        readonly Dictionary<TickSite, bool> _foldouts = new Dictionary<TickSite, bool>();
        readonly List<string> _alerts = new List<string>();
        Vector2 _scroll;

        [MenuItem("Window/Sanne/Event Bus")]
        static void Open() => GetWindow<EventBusWindow>("Sanne Event Bus");

        void OnEnable()
        {
            Application.logMessageReceived += OnLog;
            EditorApplication.playModeStateChanged += OnPlayMode;
        }

        void OnDisable()
        {
            Application.logMessageReceived -= OnLog;
            EditorApplication.playModeStateChanged -= OnPlayMode;
        }

        void OnPlayMode(PlayModeStateChange c)
        {
            if (c == PlayModeStateChange.EnteredPlayMode) _alerts.Clear();
        }

        void OnLog(string message, string stack, LogType type)
        {
            if (type != LogType.Error || !message.StartsWith("[Sanne]")) return;
            if (!message.Contains("did not settle") && !message.Contains("running away")) return;
            _alerts.Add(message);
            if (_alerts.Count > 20) _alerts.RemoveAt(0);
            Repaint();
        }

        void Update()
        {
            if (EditorApplication.isPlaying) Repaint();
        }

        void OnGUI()
        {
            if (!EditorApplication.isPlaying)
            {
                EditorGUILayout.HelpBox("Enter Play Mode to see the live pipeline. " +
                    "The pipeline manifest is registered by the generated bootstrap at startup.",
                    MessageType.Info);
                return;
            }

            var manifests = EventBusDriver.Manifests;
            if (manifests.Count == 0)
            {
                EditorGUILayout.HelpBox("No pipeline registered. No assembly declares [Event] structs, " +
                    "or the source generator did not run.", MessageType.Warning);
                return;
            }

            foreach (var alert in _alerts)
                EditorGUILayout.HelpBox(alert, MessageType.Error);

            var rows = manifests
                .SelectMany(kv => kv.Value.Select(e => BuildRow(kv.Key, e)))
                .GroupBy(r => r.Entry.Tick)
                .OrderBy(g => (int)g.Key);

            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            foreach (var site in rows)
            {
                if (!_foldouts.TryGetValue(site.Key, out bool open)) open = true;
                open = EditorGUILayout.Foldout(open, site.Key.ToString(), true, EditorStyles.foldoutHeader);
                _foldouts[site.Key] = open;
                if (!open) continue;

                DrawHeader();
                foreach (var row in site.OrderBy(r => r.Entry.Phase).ThenBy(r => r.Entry.EventTypeName))
                    DrawRow(row);
                EditorGUILayout.Space(6);
            }
            EditorGUILayout.EndScrollView();
        }

        void DrawHeader()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("Phase", EditorStyles.miniBoldLabel, GUILayout.Width(50));
                GUILayout.Label("Event", EditorStyles.miniBoldLabel, GUILayout.Width(220));
                GUILayout.Label("evt", EditorStyles.miniBoldLabel, GUILayout.Width(45));
                GUILayout.Label("queued", EditorStyles.miniBoldLabel, GUILayout.Width(55));
                GUILayout.Label("mod", EditorStyles.miniBoldLabel, GUILayout.Width(40));
                GUILayout.Label("listeners", EditorStyles.miniBoldLabel, GUILayout.Width(65));
                GUILayout.Label("assembly", EditorStyles.miniBoldLabel);
            }
        }

        void DrawRow(Row row)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(row.Entry.Phase.ToString(), GUILayout.Width(50));

                string shortName = row.Entry.EventTypeName.Substring(row.Entry.EventTypeName.LastIndexOf('.') + 1);
                string label = row.StatsAvailable && row.Listeners == 0 ? "⚠ " + shortName : shortName;
                if (GUILayout.Button(new GUIContent(label, row.Entry.EventTypeName + "\nClick: open source"),
                        EditorStyles.linkLabel, GUILayout.Width(220)))
                    OpenSource(row.Entry);

                if (row.StatsAvailable)
                {
                    GUILayout.Label(row.LastFlush.ToString(), GUILayout.Width(45));
                    GUILayout.Label(row.Queued.ToString(), GUILayout.Width(55));
                    GUILayout.Label(row.Modifiers.ToString(), GUILayout.Width(40));
                    GUILayout.Label(row.Listeners.ToString(), GUILayout.Width(65));
                }
                else
                {
                    GUILayout.Label("—", GUILayout.Width(45));
                    GUILayout.Label("—", GUILayout.Width(55));
                    GUILayout.Label("—", GUILayout.Width(40));
                    GUILayout.Label("—", GUILayout.Width(65));
                }

                GUILayout.Label(row.Assembly, EditorStyles.miniLabel);
            }
        }

        Row BuildRow(string assemblyName, EventPipelineEntry entry)
        {
            var row = new Row { Entry = entry, Assembly = assemblyName };

            string lookup = string.IsNullOrEmpty(entry.MetadataTypeName)
                ? entry.EventTypeName
                : entry.MetadataTypeName;
            string key = lookup + ", " + assemblyName;
            if (!_typeCache.TryGetValue(key, out var eventType))
            {
                eventType = Type.GetType(key) ?? Type.GetType(lookup);
                _typeCache[key] = eventType;
            }
            if (eventType == null) return row;

            var bus = typeof(EventBus<>).MakeGenericType(eventType);
            row.Listeners      = (int)bus.GetProperty("Count").GetValue(null);
            row.Modifiers      = (int)bus.GetProperty("ModifierCount").GetValue(null);
            row.Queued         = (int)bus.GetProperty("QueuedCount").GetValue(null);
            row.LastFlush      = (int)bus.GetProperty("LastFlushCount").GetValue(null);
            row.StatsAvailable = true;
            return row;
        }

        static void OpenSource(EventPipelineEntry entry)
        {
            if (string.IsNullOrEmpty(entry.SourceFile)) return;
            UnityEditorInternal.InternalEditorUtility.OpenFileAtLineExternal(entry.SourceFile, entry.SourceLine);
        }
    }
}

#pragma warning disable 618
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;

namespace Sanne.EventBus.TestSupport
{

    public sealed class SanneListenerLeakException : Exception
    {
        public SanneListenerLeakException(string message) : base(message) { }
    }

    public static class SanneTest
    {
        private const string BootstrapTypeName = "Sanne.EventBus.Generated.EventBusBootstrap";
        private const string BootstrapMethod   = "AutoRegister";

        private static bool _bootstrapped;

        public static void EnsureBootstrapped()
        {
            if (_bootstrapped || EventBusDriver.HasRegistrations)
            {
                _bootstrapped = true;
                return;
            }

            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type type;
                try { type = assembly.GetType(BootstrapTypeName, throwOnError: false); }
                catch (ReflectionTypeLoadException) { continue; }
                if (type == null) continue;

                var method = type.GetMethod(BootstrapMethod,
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                method?.Invoke(null, null);
            }

            _bootstrapped = true;
        }

        public static void ResetAll()
        {
            EnsureBootstrapped();
            EventBusDriver.InvokeInitializers();
        }

        public static void FlushFrame()
        {
            EnsureBootstrapped();
            EventBusDriver.RunAllSites();
        }

        public static void FlushPhase(int phase)
        {
            EnsureBootstrapped();
            EventBusDriver.RunPhase(phase);
        }

        public static void FlushPhase(Enum phase)
            => FlushPhase(Convert.ToInt32(phase));

        public static void AssertNoListeners()
        {
            EnsureBootstrapped();

            var leaked = new List<string>();
            foreach (var manifest in EventBusDriver.Manifests)
            {
                foreach (var entry in manifest.Value)
                {
                    int count = ListenerCountOf(entry, manifest.Key);
                    if (count > 0)
                        leaked.Add($"  {entry.EventTypeName} — {count} listener(s), declared in {manifest.Key}");
                }
            }

            if (leaked.Count == 0) return;

            var sb = new StringBuilder();
            sb.AppendLine("Listeners are still subscribed after the test:");
            leaked.Sort(StringComparer.Ordinal);
            foreach (var line in leaked) sb.AppendLine(line);
            sb.AppendLine();
            sb.Append("The bus holds a strong reference to every listener, so whatever owns these will ");
            sb.Append("never be collected and will keep receiving events. Unsubscribe it (or call ");
            sb.Append("UnsubscribeEvents()) where its lifetime ends, or call SanneTest.ResetAll() in TearDown ");
            sb.Append("if the leak is only the test's own wiring.");
            throw new SanneListenerLeakException(sb.ToString());
        }

        private static int ListenerCountOf(EventPipelineEntry entry, string assemblyName)
        {
            string name = string.IsNullOrEmpty(entry.MetadataTypeName)
                ? entry.EventTypeName
                : entry.MetadataTypeName;

            var type = Type.GetType(name + ", " + assemblyName) ?? Type.GetType(name);
            if (type == null)
                throw new SanneListenerLeakException(
                    $"Cannot resolve event type '{name}' from assembly '{assemblyName}', so " +
                    "AssertNoListeners cannot tell whether it still has listeners. Refusing to report a " +
                    "pass it did not verify — please file this, it is a bug in the package.");

            var bus = typeof(EventBus<>).MakeGenericType(type);
            return (int)bus.GetProperty("Count").GetValue(null);
        }

        public static void DisposeAll()
        {
            if (!_bootstrapped && !EventBusDriver.HasRegistrations) return;
            EventBusDriver.InvokeDisposers();
        }
    }
}

using Microsoft.CodeAnalysis;
using System.Collections.Generic;

namespace Sanne.EventBus.Generators
{

    internal sealed class PhaseMap
    {
        private readonly Dictionary<int, TickSiteKind> _map = new Dictionary<int, TickSiteKind>();

        private readonly Dictionary<int, string> _owner = new Dictionary<int, string>();

        public TickSiteKind TickOf(int phase)
            => _map.TryGetValue(phase, out var tick) ? tick : TickSiteKind.LateUpdate;

        public static PhaseMap Build(Compilation compilation, List<Diagnostic> diagnostics)
        {
            var map = new PhaseMap();

            map.ScanAssembly(compilation.Assembly, diagnostics);
            foreach (var reference in compilation.References)
            {
                if (compilation.GetAssemblyOrModuleSymbol(reference) is IAssemblySymbol asm &&
                    !IsFrameworkAssembly(asm.Name))
                {
                    map.ScanAssembly(asm, diagnostics);
                }
            }
            return map;
        }

        private static bool IsFrameworkAssembly(string name)
            => name.StartsWith("System") || name.StartsWith("Unity") || name.StartsWith("UnityEngine")
            || name.StartsWith("UnityEditor") || name.StartsWith("Microsoft.") || name.StartsWith("Mono.")
            || name == "mscorlib" || name == "netstandard" || name.StartsWith("nunit");

        private void ScanAssembly(IAssemblySymbol assembly, List<Diagnostic> diagnostics)
            => ScanNamespace(assembly.GlobalNamespace, diagnostics);

        private void ScanNamespace(INamespaceSymbol ns, List<Diagnostic> diagnostics)
        {
            foreach (var member in ns.GetMembers())
            {
                if (member is INamespaceSymbol child)
                {
                    ScanNamespace(child, diagnostics);
                }
                else if (member is INamedTypeSymbol type && type.TypeKind == TypeKind.Enum)
                {
                    ReadPhaseSet(type, diagnostics);
                }
            }
        }

        private void ReadPhaseSet(INamedTypeSymbol enumType, List<Diagnostic> diagnostics)
        {
            bool isPhaseSet = false;
            foreach (var ad in enumType.GetAttributes())
            {
                if (ad.AttributeClass?.ToDisplayString() == "Sanne.EventBus.EventPhaseSetAttribute")
                {
                    isPhaseSet = true;
                    break;
                }
            }
            if (!isPhaseSet) return;

            var members = new List<(int Value, TickSiteKind Tick, string Name, Location Location)>();
            foreach (var m in enumType.GetMembers())
            {
                if (!(m is IFieldSymbol f) || !f.HasConstantValue) continue;

                var tick = TickSiteKind.LateUpdate;
                foreach (var ad in f.GetAttributes())
                {
                    if (ad.AttributeClass?.ToDisplayString() == "Sanne.EventBus.TickAttribute" &&
                        ad.ConstructorArguments.Length >= 1 && ad.ConstructorArguments[0].Value != null)
                    {
                        tick = (TickSiteKind)System.Convert.ToInt32(ad.ConstructorArguments[0].Value);
                        break;
                    }
                }

                members.Add((System.Convert.ToInt32(f.ConstantValue), tick, f.Name,
                             f.Locations.Length > 0 ? f.Locations[0] : Location.None));
            }
            members.Sort((a, b) => a.Value.CompareTo(b.Value));

            for (int i = 1; i < members.Count; i++)
            {
                if (members[i].Tick < members[i - 1].Tick)
                {
                    diagnostics.Add(Diagnostic.Create(SebDescriptors.SEB010,
                        members[i].Location.IsInSource ? members[i].Location :
                            (enumType.Locations.Length > 0 ? enumType.Locations[0] : Location.None),
                        enumType.Name,
                        members[i].Name, members[i].Value, members[i].Tick,
                        members[i - 1].Name, members[i - 1].Value, members[i - 1].Tick));
                }
            }

            string owner = enumType.ToDisplayString();
            foreach (var m in members)
            {
                if (_map.TryGetValue(m.Value, out var known))
                {
                    if (known != m.Tick)
                    {
                        diagnostics.Add(Diagnostic.Create(SebDescriptors.SEB010b,
                            m.Location.IsInSource ? m.Location :
                                (enumType.Locations.Length > 0 ? enumType.Locations[0] : Location.None),
                            m.Value, _owner[m.Value], known, owner, m.Tick));
                    }
                    continue;
                }
                _map[m.Value]  = m.Tick;
                _owner[m.Value] = owner;
            }
        }
    }
}

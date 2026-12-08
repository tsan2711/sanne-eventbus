using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Sanne.EventBus.Generators
{
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class EventBusAnalyzers : DiagnosticAnalyzer
    {
        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
            ImmutableArray.Create(SebDescriptors.SEB001, SebDescriptors.SEB008,
                                  SebDescriptors.SEB012, SebDescriptors.SEB013,
                                  SebDescriptors.SEB017, SebDescriptors.SEB018,
                                  SebDescriptors.SEB019, SebDescriptors.SEB020,
                                  SebDescriptors.SEB021);

        public override void Initialize(AnalysisContext context)
        {
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.EnableConcurrentExecution();

            context.RegisterCompilationStartAction(start =>
            {
                var listenerIface = start.Compilation.GetTypeByMetadataName("Sanne.EventBus.IEventListener`1");
                var modifierIface = start.Compilation.GetTypeByMetadataName("Sanne.EventBus.IEventModifier`1");
                if (listenerIface == null || modifierIface == null) return;

                start.RegisterSymbolAction(
                    ctx => CheckEventAttributePresent(ctx, listenerIface, modifierIface),
                    SymbolKind.NamedType);

                start.RegisterOperationAction(
                    ctx => CheckPublishSite(ctx, listenerIface, modifierIface),
                    OperationKind.Invocation);

                start.RegisterOperationAction(
                    ctx => CheckListenerMutation(ctx, listenerIface),
                    OperationKind.SimpleAssignment, OperationKind.CompoundAssignment,
                    OperationKind.Increment, OperationKind.Decrement);

                start.RegisterSymbolStartAction(CheckAutoSubscribeBalance, SymbolKind.NamedType);

                start.RegisterSymbolStartAction(
                    ctx => CheckMonoBehaviourBalance(ctx, listenerIface), SymbolKind.NamedType);

                var phaseMap = new Lazy<PhaseMap>(
                    () => PhaseMap.Build(start.Compilation, new List<Diagnostic>()));

                start.RegisterOperationAction(
                    ctx => CheckPublishFramePosition(ctx, phaseMap),
                    OperationKind.Invocation);
            });
        }

        private static void CheckStrayListenerOrder(SymbolAnalysisContext ctx, INamedTypeSymbol type,
            INamedTypeSymbol listenerIface)
        {
            bool ordered = false;
            foreach (var ad in type.GetAttributes())
            {
                if (ad.AttributeClass?.ToDisplayString() != "Sanne.EventBus.ListenerOrderAttribute") continue;
                ordered = true;
                break;
            }
            if (!ordered) return;

            foreach (var iface in type.AllInterfaces)
                if (SymbolEqualityComparer.Default.Equals(iface.OriginalDefinition, listenerIface)) return;

            ctx.ReportDiagnostic(Diagnostic.Create(SebDescriptors.SEB020,
                type.Locations.Length > 0 ? type.Locations[0] : Location.None, type.Name));
        }

        private static void CheckPublishFramePosition(OperationAnalysisContext ctx, Lazy<PhaseMap> phaseMap)
        {
            var invocation = (IInvocationOperation)ctx.Operation;
            var target = invocation.TargetMethod;
            if (target.Name != "Publish" || target.Parameters.Length != 1) return;
            if (!(target.Parameters[0].Type is INamedTypeSymbol published) || published.TypeKind != TypeKind.Struct) return;
            if (!EventModel.TryGetDeclaredPhase(published, out int phase)) return;

            for (var parent = invocation.Parent; parent != null; parent = parent.Parent)
            {
                if (parent.Kind == OperationKind.AnonymousFunction ||
                    parent.Kind == OperationKind.LocalFunction) return;
            }

            if (!(ctx.ContainingSymbol is IMethodSymbol method)) return;
            if (!TryGetFramePosition(method, out var publishSite, out string where)) return;

            var eventSite = phaseMap.Value.TickOf(phase);
            if (publishSite <= eventSite) return;

            ctx.ReportDiagnostic(Diagnostic.Create(SebDescriptors.SEB019,
                invocation.Syntax.GetLocation(),
                published.Name, where, phase, eventSite, publishSite, EarlierSites(eventSite)));
        }

        private static bool TryGetFramePosition(IMethodSymbol method, out TickSiteKind site, out string where)
        {
            site  = default;
            where = null;

            if (method.MethodKind != MethodKind.Ordinary) return false;
            if (method.IsAsync || method.Parameters.Length != 0) return false;

            var type = method.ContainingType;
            if (type == null) return false;

            if (ListenerModel.IsMonoBehaviour(type))
            {
                switch (method.Name)
                {
                    case "FixedUpdate":
                        site = TickSiteKind.FixedUpdate; where = "MonoBehaviour.FixedUpdate()"; return true;
                    case "Update":
                        site = TickSiteKind.Update;      where = "MonoBehaviour.Update()";      return true;
                    case "LateUpdate":
                        site = TickSiteKind.LateUpdate;  where = "MonoBehaviour.LateUpdate()";  return true;
                }
            }

            foreach (var iface in type.AllInterfaces)
            {
                if (iface.ContainingNamespace?.ToDisplayString() != "VContainer.Unity") continue;

                TickSiteKind candidate;
                string member;
                switch (iface.Name)
                {
                    case "IFixedTickable": candidate = TickSiteKind.FixedUpdate; member = "FixedTick"; break;
                    case "ITickable":      candidate = TickSiteKind.Update;      member = "Tick";      break;
                    case "ILateTickable":  candidate = TickSiteKind.LateUpdate;  member = "LateTick";  break;
                    default: continue;
                }
                if (method.Name != member) continue;

                var ifaceMethod = iface.GetMembers(member).FirstOrDefaultMethod();
                if (ifaceMethod == null) continue;
                if (!SymbolEqualityComparer.Default.Equals(
                        type.FindImplementationForInterfaceMember(ifaceMethod), method)) continue;

                site  = candidate;
                where = $"{iface.Name}.{member}()";
                return true;
            }

            return false;
        }

        private static string EarlierSites(TickSiteKind eventSite)
        {
            switch (eventSite)
            {
                case TickSiteKind.EarlyUpdate:
                    return "a method running before EarlyUpdate";
                case TickSiteKind.FixedUpdate:
                    return "FixedUpdate() or IFixedTickable.FixedTick()";
                case TickSiteKind.Update:
                    return "Update() or ITickable.Tick()";
                default:
                    return "LateUpdate() or ILateTickable.LateTick()";
            }
        }

        private sealed class BalanceState
        {
            public volatile bool Subscribed;
            public volatile bool Unsubscribed;
        }

        private static void CheckAutoSubscribeBalance(SymbolStartAnalysisContext ctx)
        {
            if (!(ctx.Symbol is INamedTypeSymbol type)) return;
            if (!ListenerModel.HasAutoSubscribe(type)) return;

            var model = ListenerModel.Build(type);
            if (model.EventTypes.Count == 0 || !model.IsPartial || model.GeneratesLifecycle) return;

            var state = new BalanceState();

            ctx.RegisterOperationAction(op =>
            {
                var name = ((IInvocationOperation)op.Operation).TargetMethod.Name;
                if (name == ListenerModel.SubscribeMethod)        state.Subscribed   = true;
                else if (name == ListenerModel.UnsubscribeMethod) state.Unsubscribed = true;
            }, OperationKind.Invocation);

            ctx.RegisterSymbolEndAction(end =>
            {
                var location = type.Locations.Length > 0 ? type.Locations[0] : Location.None;

                if (!state.Subscribed)
                    end.ReportDiagnostic(Diagnostic.Create(SebDescriptors.SEB017, location, type.Name));
                else if (!state.Unsubscribed)
                    end.ReportDiagnostic(Diagnostic.Create(SebDescriptors.SEB018, location, type.Name));
            });
        }

        /// <summary>
        /// SEB021 — a MonoBehaviour listener that subscribes and never unsubscribes.
        ///
        /// <para>The runtime does catch this: when a listener is a destroyed UnityEngine.Object the bus
        /// logs and detaches it. But that check costs a native null-comparison per listener per event,
        /// so it is compiled into editor and development builds only — meaning the bug is invisible
        /// exactly where it bites, in a shipped build. Rather than pay that cost on every dispatch, this
        /// moves the failure to compile time, where it costs nothing at runtime.</para>
        ///
        /// <para>Scoped to MonoBehaviour on purpose. A plain service that leaks a subscription wastes
        /// memory and keeps receiving events, which SEB018 already covers for the [AutoSubscribe] path;
        /// a destroyed Unity object additionally THROWS on every subsequent event, and only Unity
        /// objects can be destroyed out from under a live reference.</para>
        /// </summary>
        private static void CheckMonoBehaviourBalance(SymbolStartAnalysisContext ctx,
            INamedTypeSymbol listenerIface)
        {
            if (!(ctx.Symbol is INamedTypeSymbol type) || type.TypeKind != TypeKind.Class) return;
            if (type.IsAbstract) return;
            if (!DerivesFromMonoBehaviour(type)) return;

            // [AutoSubscribe] types are SEB017/SEB018's job — and when the generator emits the
            // lifecycle pair itself there is nothing left to get wrong.
            if (ListenerModel.HasAutoSubscribe(type)) return;

            bool isListener = false;
            foreach (var iface in type.AllInterfaces)
                if (SymbolEqualityComparer.Default.Equals(iface.OriginalDefinition, listenerIface))
                { isListener = true; break; }
            if (!isListener) return;

            // A detach helper inherited from a base class is invisible here: the operation callbacks
            // below only see THIS symbol's bodies, so `OnDisable() => base.Detach()` reads as a class
            // that subscribes and never unsubscribes. Stay quiet whenever a base type in source so much
            // as mentions unsubscribing. This is a coarse, syntactic check on purpose — it can only
            // ever silence the diagnostic, never raise it, and a missed leak costs far less than a
            // warning on correct code, which is how a whole analyzer ends up switched off.
            if (BaseTypeMentionsUnsubscribe(type)) return;

            var state = new BalanceState();

            ctx.RegisterOperationAction(op =>
            {
                var method = ((IInvocationOperation)op.Operation).TargetMethod;
                if (!IsBusSubscription(method, listenerIface)) return;
                if (method.Name == "Subscribe")        state.Subscribed   = true;
                else if (method.Name == "Unsubscribe") state.Unsubscribed = true;
            }, OperationKind.Invocation);

            ctx.RegisterSymbolEndAction(end =>
            {
                // Only report when this class is demonstrably the one that subscribed. A MonoBehaviour
                // handed to someone else's Subscribe call is unusual, and guessing there would put a
                // warning on code whose lifecycle this analyzer cannot see.
                if (!state.Subscribed || state.Unsubscribed) return;

                end.ReportDiagnostic(Diagnostic.Create(SebDescriptors.SEB021,
                    type.Locations.Length > 0 ? type.Locations[0] : Location.None, type.Name));
            });
        }

        /// <summary>
        /// True for <c>Events.X.Subscribe(l)</c> / <c>EventBus&lt;T&gt;.Subscribe(l)</c> and their
        /// Unsubscribe twins. Both take exactly one <c>IEventListener&lt;T&gt;</c>, which is what
        /// separates them from any other method that happens to be called "Subscribe".
        /// </summary>
        private static bool IsBusSubscription(IMethodSymbol method, INamedTypeSymbol listenerIface)
        {
            if (method.Name != "Subscribe" && method.Name != "Unsubscribe") return false;
            if (method.Parameters.Length != 1) return false;

            var param = method.Parameters[0].Type as INamedTypeSymbol;
            return param != null &&
                   SymbolEqualityComparer.Default.Equals(param.OriginalDefinition, listenerIface);
        }

        /// <summary>
        /// True if any base class written in this compilation mentions unsubscribing at all. Deliberately
        /// matches on the identifier rather than resolving the call: the point is to find a reason to stay
        /// silent, and over-matching here only costs a missed warning.
        /// </summary>
        private static bool BaseTypeMentionsUnsubscribe(INamedTypeSymbol type)
        {
            for (var b = type.BaseType; b != null; b = b.BaseType)
            {
                if (b.ToDisplayString() == "UnityEngine.MonoBehaviour") return false;

                foreach (var reference in b.DeclaringSyntaxReferences)
                {
                    var syntax = reference.GetSyntax();
                    foreach (var node in syntax.DescendantNodes())
                    {
                        if (!(node is Microsoft.CodeAnalysis.CSharp.Syntax.IdentifierNameSyntax id)) continue;
                        var text = id.Identifier.ValueText;
                        if (text == "Unsubscribe" || text == ListenerModel.UnsubscribeMethod) return true;
                    }
                }
            }
            return false;
        }

        private static bool DerivesFromMonoBehaviour(INamedTypeSymbol type)
        {
            for (var b = type.BaseType; b != null; b = b.BaseType)
                if (b.ToDisplayString() == "UnityEngine.MonoBehaviour") return true;
            return false;
        }

        private static void CheckEventAttributePresent(SymbolAnalysisContext ctx,
            INamedTypeSymbol listenerIface, INamedTypeSymbol modifierIface)
        {
            if (!(ctx.Symbol is INamedTypeSymbol type) || type.TypeKind != TypeKind.Class && type.TypeKind != TypeKind.Struct) return;

            CheckStrayListenerOrder(ctx, type, listenerIface);

            foreach (var iface in type.AllInterfaces)
            {
                bool isListener = SymbolEqualityComparer.Default.Equals(iface.OriginalDefinition, listenerIface);
                bool isModifier = SymbolEqualityComparer.Default.Equals(iface.OriginalDefinition, modifierIface);
                if (!isListener && !isModifier) continue;
                if (!(iface.TypeArguments[0] is INamedTypeSymbol arg) || arg.TypeKind != TypeKind.Struct) continue;
                if (arg.TypeParameters.Length > 0) continue;
                if (EventModel.TryGetDeclaredPhase(arg, out _)) continue;

                ctx.ReportDiagnostic(Diagnostic.Create(SebDescriptors.SEB001,
                    type.Locations.Length > 0 ? type.Locations[0] : Location.None,
                    type.Name, arg.Name));
            }
        }

        private static void CheckPublishSite(OperationAnalysisContext ctx,
            INamedTypeSymbol listenerIface, INamedTypeSymbol modifierIface)
        {
            var invocation = (IInvocationOperation)ctx.Operation;
            var target = invocation.TargetMethod;
            if (target.Name != "Publish" || target.Parameters.Length != 1) return;
            if (!(target.Parameters[0].Type is INamedTypeSymbol published) || published.TypeKind != TypeKind.Struct) return;
            if (!EventModel.TryGetDeclaredPhase(published, out int publishedPhase)) return;

            if (!(ctx.ContainingSymbol is IMethodSymbol method)) return;
            var containingType = method.ContainingType;
            if (containingType == null) return;

            foreach (var iface in containingType.AllInterfaces)
            {
                bool isListener = SymbolEqualityComparer.Default.Equals(iface.OriginalDefinition, listenerIface);
                bool isModifier = SymbolEqualityComparer.Default.Equals(iface.OriginalDefinition, modifierIface);
                if (!isListener && !isModifier) continue;

                var ifaceMethod = iface.GetMembers(isListener ? "OnEvent" : "Modify").FirstOrDefaultMethod();
                if (ifaceMethod == null) continue;
                if (!SymbolEqualityComparer.Default.Equals(
                        containingType.FindImplementationForInterfaceMember(ifaceMethod), method)) continue;

                if (isModifier)
                {
                    ctx.ReportDiagnostic(Diagnostic.Create(SebDescriptors.SEB012,
                        invocation.Syntax.GetLocation(),
                        containingType.Name, published.Name));
                    return;
                }

                if (!(iface.TypeArguments[0] is INamedTypeSymbol handled)) continue;
                if (!EventModel.TryGetDeclaredPhase(handled, out int currentPhase)) continue;
                if (publishedPhase < currentPhase)
                {
                    ctx.ReportDiagnostic(Diagnostic.Create(SebDescriptors.SEB008,
                        invocation.Syntax.GetLocation(),
                        published.Name, publishedPhase, handled.Name, currentPhase));
                }
                return;
            }
        }

        private static void CheckListenerMutation(OperationAnalysisContext ctx, INamedTypeSymbol listenerIface)
        {
            IOperation targetOp = ctx.Operation switch
            {
                IAssignmentOperation asg => asg.Target,
                IIncrementOrDecrementOperation inc => inc.Target,
                _ => null,
            };
            if (targetOp == null) return;

            var param = FindInParameter(targetOp);
            if (param == null || param.RefKind != RefKind.In) return;

            if (!(ctx.ContainingSymbol is IMethodSymbol method) || method.Name != "OnEvent") return;
            var containingType = method.ContainingType;
            if (containingType == null) return;

            foreach (var iface in containingType.AllInterfaces)
            {
                if (!SymbolEqualityComparer.Default.Equals(iface.OriginalDefinition, listenerIface)) continue;
                if (!(iface.TypeArguments[0] is INamedTypeSymbol handled)) continue;
                if (!SymbolEqualityComparer.Default.Equals(param.Type, handled)) continue;

                ctx.ReportDiagnostic(Diagnostic.Create(SebDescriptors.SEB013,
                    ctx.Operation.Syntax.GetLocation(),
                    handled.Name, EventModel.StripEventSuffix(handled.Name)));
                return;
            }
        }

        private static IParameterSymbol FindInParameter(IOperation op)
        {
            if (op == null) return null;
            switch (op)
            {
                case IParameterReferenceOperation p:
                    return p.Parameter;
                case IFieldReferenceOperation f:
                    return FindInParameter(f.Instance);
                case IPropertyReferenceOperation pr:
                    return FindInParameter(pr.Instance);
                case IInvalidOperation _:
                {
                    foreach (var child in op.ChildOperations)
                    {
                        var found = FindInParameter(child);
                        if (found != null) return found;
                    }
                    return null;
                }
                default:
                    return null;
            }
        }
    }

    internal static class SymbolExtensions
    {
        public static IMethodSymbol FirstOrDefaultMethod(this ImmutableArray<ISymbol> members)
        {
            foreach (var m in members)
                if (m is IMethodSymbol method) return method;
            return null;
        }
    }
}

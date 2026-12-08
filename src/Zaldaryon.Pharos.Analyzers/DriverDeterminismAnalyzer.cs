using System;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Zaldaryon.Pharos.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DriverDeterminismAnalyzer : DiagnosticAnalyzer
{
    private static readonly LocalizableString Title = "Nondeterministic time or randomness used by a driver";
    private static readonly LocalizableString MessageFormat = "'{0}' reads a nondeterministic source inside a Pharos driver; use a virtual clock or seeded random source";
    private static readonly LocalizableString Description = "Driver methods must use replayable time and random sources. Wall-clock measurements must be declared explicitly.";
    private static readonly LocalizableString MissingTimeDomainTitle = "Driver method has no declared time domain";
    private static readonly LocalizableString MissingTimeDomainMessage = "Public driver method '{0}' must declare its time domain with TimeDomainAttribute";
    private static readonly LocalizableString InvalidTimeDomainTitle = "Driver method has an invalid time-domain declaration";
    private static readonly LocalizableString InvalidTimeDomainMessage = "TimeDomainAttribute on '{0}' {1}";
    private static readonly LocalizableString UndeclaredTicksMessage = "Driver method '{0}' advances server ticks or client frames but does not declare TimeDomain.Ticks";

    public static readonly DiagnosticDescriptor Rule = new(
        DiagnosticIds.NondeterministicDriverSource,
        Title,
        MessageFormat,
        "Reliability",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: Description);

    public static readonly DiagnosticDescriptor MissingTimeDomainRule = new(
        DiagnosticIds.DriverMethodMissingTimeDomain,
        MissingTimeDomainTitle,
        MissingTimeDomainMessage,
        "Reliability",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "Every public method declared by a Pharos driver must explicitly declare the time domains it may use.");

    public static readonly DiagnosticDescriptor InvalidTimeDomainRule = new(
        DiagnosticIds.InvalidDriverTimeDomain,
        InvalidTimeDomainTitle,
        InvalidTimeDomainMessage,
        "Reliability",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "Time-domain flags must be known, and wall-clock measurements must explain their use.");

    public static readonly DiagnosticDescriptor UndeclaredTicksRule = new(
        DiagnosticIds.DriverTicksNotDeclared,
        "Driver method advances ticks or frames without declaring them",
        UndeclaredTicksMessage,
        "Reliability",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "Methods that explicitly advance server ticks or client frames must include the Ticks time domain.");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule, MissingTimeDomainRule, InvalidTimeDomainRule, UndeclaredTicksRule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterOperationAction(AnalyzeProperty, OperationKind.PropertyReference);
        context.RegisterOperationAction(AnalyzeInvocation, OperationKind.Invocation);
        context.RegisterOperationAction(AnalyzeObjectCreation, OperationKind.ObjectCreation);
        context.RegisterSymbolAction(AnalyzePublicDriverMethod, SymbolKind.Method);
    }

    private static void AnalyzePublicDriverMethod(SymbolAnalysisContext context)
    {
        IMethodSymbol method = (IMethodSymbol)context.Symbol;
        if (method.IsImplicitlyDeclared || method.MethodKind != MethodKind.Ordinary ||
            method.DeclaredAccessibility != Accessibility.Public || method.PartialDefinitionPart != null ||
            !IsPharosDriver(method))
        {
            return;
        }

        foreach (AttributeData attribute in method.GetAttributes())
        {
            if (attribute.AttributeClass?.ToDisplayString() != "Zaldaryon.Pharos.TimeDomainAttribute") continue;
            AnalyzeTimeDomainAttribute(context, method, attribute);
        }

        foreach (AttributeData attribute in method.GetAttributes())
        {
            if (attribute.AttributeClass?.ToDisplayString() == "Zaldaryon.Pharos.TimeDomainAttribute") return;
        }

        context.ReportDiagnostic(Diagnostic.Create(MissingTimeDomainRule, method.Locations[0], method.Name));
    }

    private static void AnalyzeProperty(OperationAnalysisContext context)
    {
        if (!IsPharosDriver(context.ContainingSymbol)) return;

        IPropertySymbol property = ((IPropertyReferenceOperation)context.Operation).Property;
        string typeName = property.ContainingType.ToDisplayString();
        string? source = null;

        if (typeName is "System.DateTime" or "System.DateTimeOffset" &&
            property.Name is "Now" or "UtcNow" or "Today")
        {
            source = $"{property.ContainingType.Name}.{property.Name}";
        }
        else if (typeName == "System.Environment" && property.Name is "TickCount" or "TickCount64")
        {
            source = $"Environment.{property.Name}";
        }
        else if (typeName == "System.Random" && property.Name == "Shared")
        {
            context.ReportDiagnostic(Diagnostic.Create(Rule, context.Operation.Syntax.GetLocation(), "Random.Shared"));
            return;
        }
        else if (typeName == "System.Diagnostics.Stopwatch" &&
                 property.Name is "Elapsed" or "ElapsedMilliseconds" or "ElapsedTicks")
        {
            if (IsCalendarVirtualClockBridge(context, context.ContainingSymbol as IMethodSymbol)) return;
            source = $"Stopwatch.{property.Name}";
        }

        ReportUnlessDeclaredMeasurement(context, source);
    }

    private static void AnalyzeInvocation(OperationAnalysisContext context)
    {
        if (!IsPharosDriver(context.ContainingSymbol)) return;

        IMethodSymbol method = ((IInvocationOperation)context.Operation).TargetMethod;
        if (IsTickOrFrameStep(method) &&
            context.ContainingSymbol is IMethodSymbol caller &&
            caller.MethodKind == MethodKind.Ordinary &&
            caller.DeclaredAccessibility == Accessibility.Public &&
            HasAnyTimeDomain(caller) &&
            !HasTimeDomain(caller, TimeDomainValues.Ticks))
        {
            context.ReportDiagnostic(Diagnostic.Create(UndeclaredTicksRule, context.Operation.Syntax.GetLocation(), caller.Name));
        }

        if (method.ContainingType.ToDisplayString() != "System.Diagnostics.Stopwatch" ||
            method.Name is not ("StartNew" or "GetTimestamp" or "GetElapsedTime"))
        {
            return;
        }

        ReportUnlessDeclaredMeasurement(context, $"Stopwatch.{method.Name}");
    }

    private static void AnalyzeObjectCreation(OperationAnalysisContext context)
    {
        if (!IsPharosDriver(context.ContainingSymbol)) return;

        IObjectCreationOperation creation = (IObjectCreationOperation)context.Operation;
        string typeName = creation.Type?.ToDisplayString() ?? string.Empty;

        if (typeName == "System.Random" && creation.Constructor?.Parameters.Length == 0)
        {
            context.ReportDiagnostic(Diagnostic.Create(Rule, creation.Syntax.GetLocation(), "new Random()"));
            return;
        }

        if (typeName == "System.Diagnostics.Stopwatch")
        {
            ReportUnlessDeclaredMeasurement(context, "new Stopwatch()");
        }
    }

    private static void ReportUnlessDeclaredMeasurement(OperationAnalysisContext context, string? source)
    {
        if (source is null) return;

        IMethodSymbol? method = context.ContainingSymbol as IMethodSymbol;
        if (IsWallClockMeasurement(method)) return;

        context.ReportDiagnostic(Diagnostic.Create(Rule, context.Operation.Syntax.GetLocation(), source));
    }

    private static bool IsPharosDriver(ISymbol containingSymbol)
    {
        for (INamedTypeSymbol? type = containingSymbol.ContainingType; type != null; type = type.ContainingType)
        {
            if (!type.Name.EndsWith("Driver", StringComparison.Ordinal)) continue;

            string ns = type.ContainingNamespace.ToDisplayString();
            return ns == "Zaldaryon.Pharos" || ns.StartsWith("Zaldaryon.Pharos.", StringComparison.Ordinal);
        }

        return false;
    }

    private static bool IsWallClockMeasurement(IMethodSymbol? method)
        => HasTimeDomain(method, TimeDomainValues.WallClockMeasurement);

    private static bool IsTickOrFrameStep(IMethodSymbol method)
    {
        string typeName = method.ContainingType.ToDisplayString();
        return (typeName == "Zaldaryon.Pharos.Server.EmbeddedServerHost" &&
                method.Name is ("Tick" or "Ticks" or "TickUntilAsync" or "TryTickUntilAsync" or "TickUntil" or "TryTickUntil")) ||
               (typeName == "Zaldaryon.Pharos.Core.HeadlessClient" &&
                method.Name is ("Step" or "StepAsync" or "Frame" or "FrameAsync")) ||
               (typeName == "Zaldaryon.Pharos.UI.GuiDriver" && method.Name is ("StepUntilAsync" or "WaitStepUntilAsync"));
    }

    private static bool HasAnyTimeDomain(IMethodSymbol method)
    {
        foreach (AttributeData attribute in method.GetAttributes())
        {
            if (attribute.AttributeClass?.ToDisplayString() == "Zaldaryon.Pharos.TimeDomainAttribute") return true;
        }

        return false;
    }

    private static bool IsCalendarVirtualClockBridge(OperationAnalysisContext context, IMethodSymbol? method)
    {
        if (method?.Name != "ProjectedSeconds" ||
            method.ContainingType?.ToDisplayString() != "Zaldaryon.Pharos.Server.CalendarDriver.Internals" ||
            !HasTimeDomain(method, TimeDomainValues.Dt))
        {
            return false;
        }

        foreach (SyntaxReference reference in method.DeclaringSyntaxReferences)
        {
            if (reference.GetSyntax(context.CancellationToken) is not MethodDeclarationSyntax declaration) continue;
            foreach (InvocationExpressionSyntax invocation in declaration.DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                if (invocation.Expression is MemberAccessExpressionSyntax memberAccess &&
                    memberAccess.Expression.ToString() == "ServerClockPatches" &&
                    memberAccess.Name.Identifier.ValueText == "CalendarPendingMilliseconds")
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static void AnalyzeTimeDomainAttribute(SymbolAnalysisContext context, IMethodSymbol method, AttributeData attribute)
    {
        if (attribute.ConstructorArguments.Length == 0 || attribute.ConstructorArguments[0].Value is not int domain) return;

        if ((domain & ~TimeDomainValues.KnownFlags) != 0)
        {
            context.ReportDiagnostic(Diagnostic.Create(
                InvalidTimeDomainRule,
                attribute.ApplicationSyntaxReference?.GetSyntax(context.CancellationToken).GetLocation() ?? method.Locations[0],
                method.Name,
                "contains unknown flag values."));
            return;
        }

        if ((domain & TimeDomainValues.WallClockMeasurement) == 0) return;
        string? rationale = attribute.ConstructorArguments.Length > 1
            ? attribute.ConstructorArguments[1].Value as string
            : null;
        if (string.IsNullOrWhiteSpace(rationale))
        {
            context.ReportDiagnostic(Diagnostic.Create(
                InvalidTimeDomainRule,
                attribute.ApplicationSyntaxReference?.GetSyntax(context.CancellationToken).GetLocation() ?? method.Locations[0],
                method.Name,
                "uses WallClockMeasurement without a non-empty rationale."));
        }
    }

    private static bool HasTimeDomain(IMethodSymbol? method, int domainFlag)
    {
        if (method is null) return false;

        foreach (AttributeData attribute in method.GetAttributes())
        {
            if (attribute.AttributeClass?.ToDisplayString() != "Zaldaryon.Pharos.TimeDomainAttribute" ||
                attribute.ConstructorArguments.Length == 0 ||
                attribute.ConstructorArguments[0].Value is not int domain)
            {
                continue;
            }

            return (domain & domainFlag) != 0;
        }

        return false;
    }

    private static class TimeDomainValues
    {
        internal const int Dt = 1 << 2;
        internal const int WallClockMeasurement = 1 << 5;
        internal const int KnownFlags = (1 << 6) - 1;
        internal const int Ticks = 1 << 0;
    }
}

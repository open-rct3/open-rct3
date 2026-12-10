using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using System.Collections.Immutable;
using System.Linq;
using System.Resources;

namespace OpenCobra.Analyzers;

internal static class Resources {
  public static readonly ResourceManager ResourceManager = new(typeof(Resources));

  public const string Title = "Unowned reference accessed unsafely";
  public const string MessageFormat = "{0}";
  public const string Description =
      "Fields marked with [Unowned] should use WeakReference<T> and " +
      "should always check if the target is alive before accessing it.";
}

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public class UnownedReferenceAnalyzer : DiagnosticAnalyzer {
  public static readonly string UnownedRefId = "GDK001";

  private static readonly LocalizableString Title =
      new LocalizableResourceString(nameof(Resources.Title),
          Resources.ResourceManager, typeof(Resources));
  private static readonly LocalizableString MessageFormat =
      new LocalizableResourceString(nameof(Resources.MessageFormat),
          Resources.ResourceManager, typeof(Resources));
  private static readonly LocalizableString Description =
      new LocalizableResourceString(nameof(Resources.Description),
          Resources.ResourceManager, typeof(Resources));

  private const string Category = "Design";

  private static readonly DiagnosticDescriptor Rule =
      new("GDK001", Title, MessageFormat,
          Category, DiagnosticSeverity.Warning, isEnabledByDefault: true,
          description: Description);

  public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

  public override void Initialize(AnalysisContext context) {
    context.ConfigureGeneratedCodeAnalysis(
        GeneratedCodeAnalysisFlags.None);
    context.EnableConcurrentExecution();

    // Analyze field accesses (identifier and member access usage)
    context.RegisterSyntaxNodeAction(
        c => AnalyzeAccess(c, (IdentifierNameSyntax)c.Node), SyntaxKind.IdentifierName);
    context.RegisterSyntaxNodeAction(
        c => AnalyzeAccess(c, (MemberAccessExpressionSyntax)c.Node), SyntaxKind.SimpleMemberAccessExpression);
  }

  private void AnalyzeAccess(SyntaxNodeAnalysisContext context, ExpressionSyntax access) {
    // Check if we're accessing .Target or .IsAlive, inexpensively, before asking for symbols
    if (access.Parent is not MemberAccessExpressionSyntax parentAccess)
      return;

    var memberName = parentAccess.Name.Identifier.Text;
    if (memberName != "Target" && memberName != "IsAlive")
      return;

    // Get the symbol being accessed
    if (context.SemanticModel.GetSymbolInfo(access).Symbol is not IFieldSymbol symbol)
      return;

    // Check if this field has the [Unowned] attribute
    if (!HasUnownedAttribute(symbol))
      return;

    // Check if it's a WeakReference<T>
    if (!IsWeakReferenceType(symbol.Type))
      return;

    // Check if this access is protected by a null check
    if (IsProtectedByNullCheck(access, symbol.Name))
      return;

    var diagnostic = Diagnostic.Create(
        Rule,
        access.GetLocation(),
        $"Unowned reference '{symbol.Name}' accessed without null check");

    context.ReportDiagnostic(diagnostic);
  }

  private bool HasUnownedAttribute(IFieldSymbol symbol) => symbol.GetAttributes()
    .Any(attr => attr.AttributeClass?.Name == "UnownedAttribute");

  private static bool IsWeakReferenceType(ITypeSymbol type) {
    if (type is INamedTypeSymbol namedType)
      return namedType.Name == "WeakReference" ||
             (namedType.IsGenericType &&
              namedType.ConstructedFrom.Name == "WeakReference");

    return false;
  }

  private static bool IsProtectedByNullCheck(SyntaxNode access, string fieldName) {
    // Walk up the syntax tree to find if we're inside an if statement
    // checking for null or calling TryGetTarget
    var current = access.Parent;

    while (current != null) {
      // Check for if (field != null) or if (field.TryGetTarget(...))
      if (current is IfStatementSyntax ifStatement) {
        var condition = ifStatement.Condition.ToString();

        if (condition.Contains(fieldName) &&
            (condition.Contains("!= null") ||
             condition.Contains("is not null") ||
             condition.Contains("TryGetTarget"))) {
          return true;
        }
      }

      current = current.Parent;
    }

    return false;
  }
}

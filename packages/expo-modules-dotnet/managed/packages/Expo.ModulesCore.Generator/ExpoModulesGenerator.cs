using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Expo.ModulesCore.Generator;

[Generator(LanguageNames.CSharp)]
public sealed partial class ExpoModulesGenerator : IIncrementalGenerator
{
  private const string ExpoModuleAttributeMetadataName = "Expo.ModulesCore.ExpoModuleAttribute";
  private const string ExpoSharedObjectAttributeMetadataName = "Expo.ModulesCore.ExpoSharedObjectAttribute";
  private const string SharedObjectMetadataName = "Expo.ModulesCore.SharedObject";
  private const string SharedRefMetadataName = "Expo.ModulesCore.SharedRef<T>";
  private const string EventsAttributeMetadataName = "Expo.ModulesCore.EventsAttribute";
  private const string EventAttributeMetadataName = "Expo.ModulesCore.EventAttribute";
  private const string OnCreateAttributeMetadataName = "Expo.ModulesCore.OnCreateAttribute";
  private const string OnDestroyAttributeMetadataName = "Expo.ModulesCore.OnDestroyAttribute";
  private const string OnStartObservingAttributeMetadataName = "Expo.ModulesCore.OnStartObservingAttribute";
  private const string OnStopObservingAttributeMetadataName = "Expo.ModulesCore.OnStopObservingAttribute";
  private const string JSEnumAttributeMetadataName = "Expo.ModulesCore.JSEnumAttribute";
  private const string EnumMemberAttributeMetadataName = "System.Runtime.Serialization.EnumMemberAttribute";
  private const string JSAttributeMetadataName = "Expo.ModulesCore.JSAttribute";
  private const string ConstantAttributeMetadataName = "Expo.ModulesCore.ConstantAttribute";
  private const string DotnetRuntimeContextMetadataName = "Expo.ModulesCore.DotnetRuntimeContext";
  private const string JavaScriptValueMetadataName = "global::Expo.JSI.JavaScriptValue";
  private const string JavaScriptObjectMetadataName = "global::Expo.JSI.JavaScriptObject";
  private const string ArrayBufferMetadataName = "global::Expo.ModulesCore.ArrayBuffer";

  public void Initialize(IncrementalGeneratorInitializationContext context)
  {
    var modules = context.SyntaxProvider.ForAttributeWithMetadataName(
        ExpoModuleAttributeMetadataName,
        static (node, _) => node is ClassDeclarationSyntax,
        static (syntaxContext, cancellationToken) =>
            CreateModuleModel(syntaxContext, cancellationToken)
    );

    var sharedObjects = context.SyntaxProvider.ForAttributeWithMetadataName(
        ExpoSharedObjectAttributeMetadataName,
        static (node, _) => node is ClassDeclarationSyntax or RecordDeclarationSyntax,
        static (syntaxContext, cancellationToken) =>
            CreateSharedObjectModel(syntaxContext, cancellationToken)
    );

    var views = context.SyntaxProvider.ForAttributeWithMetadataName(
        ExpoViewAttributeMetadataName,
        static (node, _) => node is ClassDeclarationSyntax,
        static (syntaxContext, cancellationToken) =>
            CreateViewModel(syntaxContext, cancellationToken)
    );

    var orphanEvents = context.SyntaxProvider.ForAttributeWithMetadataName(
        EventAttributeMetadataName,
        static (node, _) => node is PropertyDeclarationSyntax,
        static (syntaxContext, cancellationToken) =>
            CreateOrphanEventModel(syntaxContext, cancellationToken)
    );

    context.RegisterSourceOutput(
        orphanEvents.Where(model => model is not null),
        static (sourceContext, model) => EmitOrphanEvent(sourceContext, model!)
    );

    var unexportedSharedObjectMembers = context.SyntaxProvider.ForAttributeWithMetadataName(
        JSAttributeMetadataName,
        static (node, _) => node is MethodDeclarationSyntax or PropertyDeclarationSyntax or IndexerDeclarationSyntax or ConstructorDeclarationSyntax,
        static (syntaxContext, cancellationToken) =>
            CreateUnexportedSharedObjectMemberDiagnostic(syntaxContext, cancellationToken)
    ).Where(static diagnostic => diagnostic is not null);

    context.RegisterSourceOutput(
        unexportedSharedObjectMembers,
        static (sourceContext, diagnostic) => sourceContext.ReportDiagnostic(ToDiagnostic(diagnostic!))
    );

    var unionDeclarations = context.SyntaxProvider.ForAttributeWithMetadataName(
        UnionAttributeMetadataName,
        static (node, _) => node is TypeDeclarationSyntax,
        static (syntaxContext, cancellationToken) =>
            CreateUnionDeclarationDiagnostics(syntaxContext, cancellationToken)
    );

    context.RegisterSourceOutput(
        unionDeclarations,
        static (sourceContext, diagnostics) =>
        {
          foreach (var diagnostic in diagnostics.Values)
          {
            sourceContext.ReportDiagnostic(ToDiagnostic(diagnostic));
          }
        }
    );

    var foreignUnionCases = context.SyntaxProvider.CreateSyntaxProvider(
        static (node, _) => node is RecordDeclarationSyntax { BaseList: not null },
        static (syntaxContext, cancellationToken) =>
            CreateForeignUnionCaseDiagnostic(syntaxContext, cancellationToken)
    ).Where(static diagnostic => diagnostic is not null);

    context.RegisterSourceOutput(
        foreignUnionCases,
        static (sourceContext, diagnostic) => sourceContext.ReportDiagnostic(ToDiagnostic(diagnostic!))
    );

    var compilationAndModels = context.CompilationProvider
        .Combine(modules.Collect())
        .Combine(sharedObjects.Collect())
        .Combine(views.Collect());

    context.RegisterSourceOutput(
        compilationAndModels,
        static (sourceContext, value) =>
        {
          var ((left, sharedObjectModels), viewModels) = value;
          var (compilation, moduleModels) = left;
          var assemblyName = compilation.AssemblyName ?? "ExpoModules";
          EmitProvider(
              sourceContext,
              assemblyName,
              moduleModels.Where(module => module is not null).Select(module => module!),
              sharedObjectModels.Where(sharedObject => sharedObject is not null).Select(sharedObject => sharedObject!),
              viewModels.Where(view => view is not null).Select(view => view!)
          );
        }
    );
  }

}

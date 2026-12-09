using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Localization.Tests;

internal static partial class SurfaceChecks
{
    private static readonly HashSet<string> VisibleProperties = new(StringComparer.Ordinal)
    {
        "Text",
        "Content",
        "Header",
        "Footer",
        "Title",
        "Subtitle",
        "Description",
        "PlaceholderText",
        "Message",
        "Label",
        "ToolTip",
        "PrimaryButtonText",
        "SecondaryButtonText",
        "CloseButtonText",
        "OnContent",
        "OffContent",
        "PaneTitle",
        "QueryIconText",
        "AutomationProperties.Name",
        "AutomationProperties.HelpText",
        "AutomationProperties.FullDescription",
        "ToolTipService.ToolTip",
    };
    private static readonly HashSet<string> TextContainers = new(StringComparer.Ordinal)
    {
        "TextBlock",
        "Run",
        "Span",
        "Bold",
        "Italic",
        "Underline",
        "Hyperlink",
        "Button",
        "HyperlinkButton",
        "CheckBox",
        "RadioButton",
        "ToggleButton",
        "ComboBoxItem",
        "ListViewItem",
        "NavigationViewItem",
        "ToolTip",
        "String",
    };

    [GeneratedRegex(@"ConverterParameter\s*=\s*([\w]+)")]
    private static partial Regex ResourceParameter();

    internal static IEnumerable<string> Xaml(string path, string input, IReadOnlySet<string> keys)
    {
        var errors = new List<string>();
        void Inspect(XObject node, string value)
        {
            var where = $"{path}:{((IXmlLineInfo)node).LineNumber}";
            value = value.Trim();
            if (value.StartsWith('{') && !value.StartsWith("{}", StringComparison.Ordinal))
            {
                if (value.Contains("Converter={StaticResource Strings}", StringComparison.Ordinal))
                {
                    var match = ResourceParameter().Match(value);
                    if (!match.Success || !keys.Contains(match.Groups[1].Value))
                    {
                        errors.Add($"{where}: unknown English key in binding {value}");
                    }
                }
                return;
            }
            if (value.Length > 0)
            {
                errors.Add($"{where}: UI literal needs a message key: {value}");
            }
        }
        var doc = XDocument.Parse(input, LoadOptions.SetLineInfo);
        foreach (var element in doc.Root!.DescendantsAndSelf())
        {
            var name = element.Name.LocalName;
            foreach (var attr in element.Attributes().Where(a => VisibleProperties.Contains(a.Name.LocalName)))
            {
                Inspect(attr, attr.Value);
            }
            if (
                name == "Setter"
                && VisibleProperties.Contains((string?)element.Attribute("Property") ?? "")
                && element.Attribute("Value") is { } setter
            )
            {
                Inspect(setter, setter.Value);
            }
            if (TextContainers.Contains(name) || VisibleProperties.Contains(name[(name.LastIndexOf('.') + 1)..]))
            {
                foreach (var text in element.Nodes().OfType<XText>())
                {
                    Inspect(text, text.Value);
                }
            }
        }
        return errors;
    }

    private static string MemberName(ExpressionSyntax expression) =>
        expression is MemberAccessExpressionSyntax member ? member.Name.Identifier.ValueText : expression.ToString();

    // Only follow expressions that directly produce the displayed value. Tests, log calls, method arguments
    // such as ToString("N0"), filenames, and switch patterns all have different semantics.
    private static IEnumerable<(SyntaxNode Node, string Text)> DirectStrings(ExpressionSyntax? expression, int depth = 0)
    {
        if (depth > 10)
        {
            return [];
        }
        IEnumerable<(SyntaxNode Node, string Text)> Follow(ExpressionSyntax? next) => DirectStrings(next, depth + 1);
        return expression switch
        {
            LiteralExpressionSyntax lit when lit.IsKind(SyntaxKind.StringLiteralExpression) => [(lit, lit.Token.ValueText)],
            InterpolatedStringExpressionSyntax fmt => fmt
                .Contents.OfType<InterpolatedStringTextSyntax>()
                .Select(text => ((SyntaxNode)text, text.TextToken.ValueText))
                .Concat(fmt.Contents.OfType<InterpolationSyntax>().SelectMany(hole => Follow(hole.Expression))),
            ConditionalExpressionSyntax cond => Follow(cond.WhenTrue).Concat(Follow(cond.WhenFalse)),
            BinaryExpressionSyntax binary when binary.IsKind(SyntaxKind.CoalesceExpression) || binary.IsKind(SyntaxKind.AddExpression) =>
                Follow(binary.Left).Concat(Follow(binary.Right)),
            SwitchExpressionSyntax sw => sw.Arms.SelectMany(arm => Follow(arm.Expression)),
            ParenthesizedExpressionSyntax paren => Follow(paren.Expression),
            CastExpressionSyntax cast => Follow(cast.Expression),
            PostfixUnaryExpressionSyntax unary when unary.IsKind(SyntaxKind.SuppressNullableWarningExpression) => Follow(unary.Operand),
            AssignmentExpressionSyntax assignment => Follow(assignment.Right),
            LambdaExpressionSyntax lambda when lambda.Body is ExpressionSyntax body => Follow(body),
            TupleExpressionSyntax tuple => tuple.Arguments.SelectMany(arg => Follow(arg.Expression)),
            InvocationExpressionSyntax call
                when call.Expression.ToString() is "string.Format" or "string.Concat" or "string.Join" or "Loc.Isolate" =>
                call.ArgumentList.Arguments.SelectMany(arg => Follow(arg.Expression)),
            IdentifierNameSyntax name => name.Ancestors()
                .OfType<BlockSyntax>()
                .SelectMany(block => block.Statements.OfType<LocalDeclarationStatementSyntax>())
                .SelectMany(statement => statement.Declaration.Variables)
                .Where(variable => variable.Span.End < name.SpanStart && variable.Identifier.ValueText == name.Identifier.ValueText)
                .Take(1)
                .SelectMany(variable => Follow(variable.Initializer?.Value)),
            _ => [],
        };
    }

    internal static IEnumerable<string> CSharp(string path, string input, IReadOnlySet<string> keys, bool uiFile, bool viewModel)
    {
        var errors = new List<string>();
        var root = CSharpSyntaxTree.ParseText(input).GetRoot();
        void CheckKey(SyntaxNode node, string key)
        {
            if (!keys.Contains(key))
            {
                errors.Add($"{path}:{node.GetLocation().GetLineSpan().StartLinePosition.Line + 1}: unknown English key {key}");
            }
        }
        void Inspect(ExpressionSyntax? expression)
        {
            foreach (var (node, text) in DirectStrings(expression).Where(value => !string.IsNullOrWhiteSpace(value.Text)))
            {
                // Conventional progressive-scan video mode names carry no words. This exemption is for this picker only.
                if (
                    path == "Views/MainPage.xaml.cs"
                    && node.FirstAncestorOrSelf<MethodDeclarationSyntax>()?.Identifier.ValueText == "PopulateResolutionList"
                    && text is "1440p" or "1080p" or "720p" or "480p"
                )
                {
                    continue;
                }
                // The editor separates two already-localized output settings with a middle dot.
                if (path == "Views/MainPage.Flow.cs" && text == " · ")
                {
                    continue;
                }
                errors.Add($"{path}:{node.GetLocation().GetLineSpan().StartLinePosition.Line + 1}: UI literal needs a message key: {text}");
            }
        }
        var keyPrefixes = keys.Select(k => k.Split('_')[0] + "_").ToHashSet(StringComparer.Ordinal);
        foreach (
            var literal in root.DescendantNodes()
                .OfType<LiteralExpressionSyntax>()
                .Where(lit => lit.IsKind(SyntaxKind.StringLiteralExpression))
        )
        {
            // Deferred messages from services and notifications often carry the key long before calling Loc.Get.
            var text = literal.Token.ValueText;
            if (text.IndexOf('_') is var separator && separator > 0 && keyPrefixes.Contains(text[..(separator + 1)]))
            {
                if (keys.Contains(text + "_Other"))
                {
                    continue;
                }
                CheckKey(literal, text);
            }
        }
        foreach (var call in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            var method = call.Expression.ToString();
            var args = call.ArgumentList.Arguments;
            if (method is "Loc.Get" or "Loc.Toast" or "Loc.Plural" && args.Count > 0)
            {
                foreach (var (node, key) in DirectStrings(args[0].Expression))
                {
                    CheckKey(node, method == "Loc.Plural" ? key + "_Other" : key);
                }
            }
            else if (method.EndsWith(".FileTypeChoices.Add", StringComparison.Ordinal) && args.Count > 0)
            {
                Inspect(args[0].Expression);
            }
            else if (
                method
                    is "AutomationProperties.SetName"
                        or "AutomationProperties.SetHelpText"
                        or "AutomationProperties.SetFullDescription"
                        or "ToolTipService.SetToolTip"
                && args.Count == 2
            )
            {
                Inspect(args[1].Expression);
            }
            else if (method is "MessageBox" && args.Count == 4)
            {
                Inspect(args[1].Expression);
                Inspect(args[2].Expression);
            }
            else if (method == "ShowStatus" && uiFile && args.Count == 3)
            {
                Inspect(args[2].Expression);
            }
            else if (method is "ShowNotice" or "SetPreviewStatus" && uiFile)
            {
                foreach (var arg in args.Take(method == "ShowNotice" ? 2 : 1))
                {
                    foreach (var (node, key) in DirectStrings(arg.Expression))
                    {
                        CheckKey(node, key);
                    }
                }
            }
        }
        foreach (var assignment in root.DescendantNodes().OfType<AssignmentExpressionSyntax>())
        {
            if ((uiFile || assignment.Left is MemberAccessExpressionSyntax) && VisibleProperties.Contains(MemberName(assignment.Left)))
            {
                Inspect(assignment.Right);
            }
        }
        if (viewModel)
        {
            foreach (
                var prop in root.DescendantNodes()
                    .OfType<PropertyDeclarationSyntax>()
                    .Where(p => p.Type.ToString() == "string" && p.Modifiers.Any(SyntaxKind.PublicKeyword))
            )
            {
                Inspect(prop.ExpressionBody?.Expression);
                Inspect(prop.Initializer?.Value);
                foreach (
                    var getter in prop.AccessorList?.Accessors.Where(accessor => accessor.IsKind(SyntaxKind.GetAccessorDeclaration)) ?? []
                )
                {
                    Inspect(getter.ExpressionBody?.Expression);
                    foreach (var ret in getter.DescendantNodes().OfType<ReturnStatementSyntax>())
                    {
                        Inspect(ret.Expression);
                    }
                }
            }
        }
        return errors.Distinct();
    }

    internal static IEnumerable<string> Scan(string app, IReadOnlySet<string> keys)
    {
        // Walk the app's authored source, excluding build/deployment products and third-party code.
        var excluded = new HashSet<string>(
            ["bin", "obj", "Vendor", "publish", "publish_sc_no_winappsdk", "publish_yockt"],
            StringComparer.OrdinalIgnoreCase
        );
        IEnumerable<string> Enumerate(string dir)
        {
            foreach (var file in Directory.EnumerateFiles(dir))
            {
                yield return file;
            }
            foreach (var child in Directory.EnumerateDirectories(dir).Where(path => !excluded.Contains(Path.GetFileName(path))))
            {
                foreach (var file in Enumerate(child))
                {
                    yield return file;
                }
            }
        }
        foreach (var file in Enumerate(app))
        {
            var rel = Path.GetRelativePath(app, file).Replace('\\', '/');
            var viewModel = rel.StartsWith("ViewModels/", StringComparison.Ordinal);
            var uiFile =
                viewModel
                || !rel.Contains('/')
                || rel.StartsWith("Views/", StringComparison.Ordinal)
                || rel.StartsWith("CustomControls/", StringComparison.Ordinal);
            if (Path.GetExtension(file) == ".xaml")
            {
                foreach (var e in Xaml(rel, File.ReadAllText(file), keys))
                {
                    yield return e;
                }
            }
            if (Path.GetExtension(file) == ".cs")
            {
                foreach (var e in CSharp(rel, File.ReadAllText(file), keys, uiFile, viewModel))
                {
                    yield return e;
                }
            }
        }
    }
}

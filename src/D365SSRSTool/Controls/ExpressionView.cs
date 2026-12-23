using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using D365KnowledgeBase.Reports;

namespace D365SSRSTool.Controls;

/// <summary>
/// A report expression, coloured by token as a code editor does: collections (<c>Fields</c>, <c>Labels</c>...),
/// functions, strings, numbers and dates, label ids, comments. A value that is not an expression shows as is.
/// </summary>
public sealed class ExpressionView : TextBlock
{
    public static readonly DependencyProperty ExpressionProperty = DependencyProperty.Register(
        nameof(Expression), typeof(string), typeof(ExpressionView), new PropertyMetadata(null, (d, _) => ((ExpressionView)d).Build()));

    // The colours of Visual Studio Code's dark theme, readable on the app's dark panels.
    private static readonly Brush CollectionBrush = Frozen(0x4F, 0xC1, 0xFF);
    private static readonly Brush FunctionBrush = Frozen(0xDC, 0xDC, 0xAA);
    private static readonly Brush StringBrush = Frozen(0xCE, 0x91, 0x78);
    private static readonly Brush NumberBrush = Frozen(0xB5, 0xCE, 0xA8);
    private static readonly Brush LabelBrush = Frozen(0x4E, 0xC9, 0xB0);
    private static readonly Brush CommentBrush = Frozen(0x6A, 0x99, 0x55);
    private static readonly Brush OperatorBrush = Frozen(0xD4, 0xD4, 0xD4);

    private static readonly HashSet<string> Collections = new(StringComparer.OrdinalIgnoreCase)
    {
        "Fields", "Parameters", "Globals", "ReportItems", "User", "Variables", "DataSets", "DataSources", "Labels",
    };

    public ExpressionView()
    {
        TextWrapping = TextWrapping.Wrap;
    }

    public string? Expression
    {
        get => (string?)GetValue(ExpressionProperty);
        set => SetValue(ExpressionProperty, value);
    }

    private void Build()
    {
        Inlines.Clear();
        string value = Expression ?? string.Empty;
        if (!RdlExpression.IsExpression(value))
        {
            Inlines.Add(new Run(value));
            return;
        }

        Inlines.Add(new Run("=") { Foreground = OperatorBrush });
        IReadOnlyList<RdlToken> tokens = RdlExpression.Tokenize(value);
        for (int i = 0; i < tokens.Count; i++)
        {
            RdlToken token = tokens[i];
            var run = new Run(token.Text);
            Brush? brush = token.Kind switch
            {
                RdlTokenKind.String => StringBrush,
                RdlTokenKind.Number or RdlTokenKind.Date => NumberBrush,
                RdlTokenKind.LabelId => LabelBrush,
                RdlTokenKind.Comment => CommentBrush,
                RdlTokenKind.Operator or RdlTokenKind.Bang or RdlTokenKind.Dot => OperatorBrush,
                RdlTokenKind.Identifier when Collections.Contains(token.Text) && Next(tokens, i)?.Kind == RdlTokenKind.Bang => CollectionBrush,
                RdlTokenKind.Identifier when Next(tokens, i)?.Kind == RdlTokenKind.OpenParen => FunctionBrush,
                _ => null,
            };
            if (brush is not null) run.Foreground = brush;
            Inlines.Add(run);
        }
    }

    private static RdlToken? Next(IReadOnlyList<RdlToken> tokens, int index)
    {
        for (int i = index + 1; i < tokens.Count; i++)
        {
            if (tokens[i].Kind != RdlTokenKind.Whitespace) return tokens[i];
        }
        return null;
    }

    private static Brush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}

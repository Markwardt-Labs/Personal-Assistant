namespace Markwardt.PersonalAssistant.Client;

/// <summary>
/// Shows markdown text as native controls: headings, paragraphs with bold, italic, strikethrough, code and links, lists (nested, ordered and task lists), quotes, code blocks, rules and tables. Everything is text that can be selected; links are marked but not followed.
/// </summary>
public sealed class MarkdownView : ContentControl
{
    static MarkdownView()
        => SourceProperty.Changed.AddClassHandler<MarkdownView>((view, _) => view.Render());

    /// <summary>
    /// Identifies the <see cref="Source" /> property.
    /// </summary>
    public static readonly StyledProperty<string?> SourceProperty = AvaloniaProperty.Register<MarkdownView, string?>(nameof(Source));

    private readonly MarkdownPipeline pipeline = new MarkdownPipelineBuilder().UseAdvancedExtensions().Build();

    private readonly FontFamily mono = new("Menlo, Consolas, DejaVu Sans Mono, monospace");

    private readonly double[] headingSizes = [22, 19, 17, 15, 14, 13];

    private readonly Regex lineBreakTag = new(@"^<br\s*/?>$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// Gets or sets the markdown text to show.
    /// </summary>
    public string? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    private void Render()
    {
        try
        {
            Content = Source is null ? null : Blocks(Markdig.Markdown.Parse(Source, pipeline));
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            Content = Plain(Source!, 14);
        }
    }

    private IBrush Brush(string key, IBrush fallback)
        => Application.Current?.Resources.TryGetResource(key, ActualThemeVariant, out object? value) == true && value is IBrush brush ? brush : fallback;

    private StackPanel Blocks(IEnumerable<Block> blocks)
    {
        StackPanel panel = new() { Spacing = 8 };

        foreach (Block block in blocks)
        {
            if (Build(block) is { } control)
            {
                panel.Children.Add(control);
            }
        }

        return panel;
    }

    private Control? Build(Block block)
        => block switch
        {
            HeadingBlock heading => Heading(heading),
            ParagraphBlock paragraph => Text(paragraph.Inline, 14, FontWeight.Normal),
            FencedCodeBlock or CodeBlock => Code((LeafBlock)block),
            QuoteBlock quote => Quote(quote),
            ListBlock list => Items(list),
            ThematicBreakBlock => new Border { Height = 1, Background = Brush("Border", Brushes.Gray), Margin = new Thickness(0, 4) },
            Table table => Tabular(table),
            HtmlBlock html => Plain(html.Lines.ToString(), 13),
            ContainerBlock container => Blocks(container),
            _ => null,
        };

    private SelectableTextBlock Plain(string text, double size)
    {
        SelectableTextBlock result = new() { FontSize = size, TextWrapping = TextWrapping.Wrap };
        result.Inlines!.Add(new Run(text));
        return result;
    }

    private SelectableTextBlock Heading(HeadingBlock heading)
    {
        int level = Math.Clamp(heading.Level, 1, 6);
        SelectableTextBlock result = Text(heading.Inline, headingSizes[level - 1], FontWeight.SemiBold);

        if (level <= 2)
        {
            result.Margin = new Thickness(0, 6, 0, 0);
        }

        return result;
    }

    private SelectableTextBlock Text(ContainerInline? inline, double size, FontWeight weight)
    {
        SelectableTextBlock result = new() { FontSize = size, FontWeight = weight, TextWrapping = TextWrapping.Wrap };

        if (inline is not null)
        {
            Fill(result.Inlines!, inline);
        }

        return result;
    }

    private string Body(LeafBlock leaf)
        => string.Join('\n', (leaf.Lines.Lines ?? []).Take(leaf.Lines.Count).Select(line => line.ToString()));

    private Border Code(LeafBlock block)
        => new()
        {
            Background = Brush("Elevated", Brushes.DimGray),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10),
            Child = new ScrollViewer
            {
                HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
                Content = new SelectableTextBlock { Text = Body(block), FontFamily = mono, FontSize = 12 },
            },
        };

    private Border Quote(QuoteBlock quote)
        => new()
        {
            BorderBrush = Brush("Accent", Brushes.Orange),
            BorderThickness = new Thickness(3, 0, 0, 0),
            Padding = new Thickness(10, 0, 0, 0),
            Opacity = 0.85,
            Child = Blocks(quote),
        };

    private StackPanel Items(ListBlock list)
    {
        StackPanel panel = new() { Spacing = 4 };
        int number = int.TryParse(list.OrderedStart, out int start) ? start : 1;

        foreach (ListItemBlock item in list.OfType<ListItemBlock>())
        {
            Grid row = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
            bool task = item.OfType<ParagraphBlock>().FirstOrDefault()?.Inline?.FirstChild is TaskList;
            TextBlock marker = new() { Text = task ? string.Empty : list.IsOrdered ? $"{number++}." : "\u2022", MinWidth = task ? 0 : 18, Margin = new Thickness(0, 0, 8, 0), FontSize = 14, HorizontalAlignment = HorizontalAlignment.Right };
            StackPanel content = Blocks(item);
            content.Spacing = 4;
            Grid.SetColumn(content, 1);
            row.Children.Add(marker);
            row.Children.Add(content);
            panel.Children.Add(row);
        }

        return panel;
    }

    private ScrollViewer Tabular(Table table)
    {
        Grid grid = new();
        int columns = Math.Max(1, table.ColumnDefinitions.Count);

        for (int column = 0; column < columns; column++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        }

        int rowIndex = 0;

        foreach (TableRow row in table.OfType<TableRow>())
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            int columnIndex = 0;

            foreach (TableCell cell in row.OfType<TableCell>())
            {
                SelectableTextBlock text = new() { FontSize = 13, FontWeight = row.IsHeader ? FontWeight.SemiBold : FontWeight.Normal, TextWrapping = TextWrapping.Wrap, MaxWidth = 260 };

                if (cell.OfType<ParagraphBlock>().FirstOrDefault()?.Inline is { } inline)
                {
                    Fill(text.Inlines!, inline);
                }

                Border border = new()
                {
                    BorderBrush = Brush("Border", Brushes.Gray),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(8, 5),
                    Background = row.IsHeader ? Brush("Elevated", Brushes.DimGray) : null,
                    Child = text,
                };

                Grid.SetRow(border, rowIndex);
                Grid.SetColumn(border, Math.Min(columnIndex, columns - 1));
                grid.Children.Add(border);
                columnIndex++;
            }

            rowIndex++;
        }

        return new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = grid };
    }

    private void Fill(InlineCollection target, ContainerInline container)
    {
        for (Markdig.Syntax.Inlines.Inline? node = container.FirstChild; node is not null; node = node.NextSibling)
        {
            switch (node)
            {
                case HtmlEntityInline entity:
                    target.Add(new Run(entity.Transcoded.ToString()));
                    break;
                case LiteralInline literal:
                    target.Add(new Run(literal.Content.ToString()));
                    break;
                case CodeInline code:
                    target.Add(new Run(code.Content) { FontFamily = mono, FontSize = 13, Background = Brush("Elevated", Brushes.DimGray) });
                    break;
                case LineBreakInline lineBreak:
                    target.Add(lineBreak.IsHard ? new LineBreak() : new Run(" "));
                    break;
                case TaskList task:
                    target.Add(new Run(task.Checked ? "\u2611" : "\u2610"));
                    break;
                case EmphasisInline emphasis:
                    Span span = emphasis.DelimiterChar == '~' ? new Span { TextDecorations = TextDecorations.Strikethrough } : emphasis.DelimiterCount >= 2 ? new Bold() : new Italic();
                    Fill(span.Inlines, emphasis);
                    target.Add(span);
                    break;
                case LinkInline { IsImage: true } image:
                    Span picture = new Italic();
                    picture.Inlines.Add(new Run("[image: "));
                    Fill(picture.Inlines, image);
                    picture.Inlines.Add(new Run("]"));
                    target.Add(picture);
                    break;
                case LinkInline link:
                    Span anchor = new() { Foreground = Brush("Accent", Brushes.Orange), TextDecorations = TextDecorations.Underline };
                    Fill(anchor.Inlines, link);
                    target.Add(anchor);
                    break;
                case AutolinkInline autolink:
                    target.Add(new Run(autolink.Url) { Foreground = Brush("Accent", Brushes.Orange), TextDecorations = TextDecorations.Underline });
                    break;
                case HtmlInline html when lineBreakTag.IsMatch(html.Tag):
                    target.Add(new LineBreak());
                    break;
                case HtmlInline html:
                    target.Add(new Run(html.Tag));
                    break;
                case ContainerInline nested:
                    Fill(target, nested);
                    break;
            }
        }
    }
}

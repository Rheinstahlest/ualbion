using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Formats.Assets;
using UAlbion.Game.Entities;
using UAlbion.Game.Events;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui.Text;

public class UiText : UiElement
{
    const int ScrollBarWidth = 4;
    const int ScrollWheelSpeed = 5; // UI pixels per scroll-wheel delta

    readonly IText _source;
    Rectangle _lastExtents = UiConstants.UiExtents; // Initial GetSize should give the constraint-free dimensions.
    int _lastVersion;
    BlockId? _blockFilter;
    int _totalHeight;
    int _scrollOffset;
    bool _isScrollable;
    int _maxLargeHeight; // 0 = never bigger

    // public UiText() => RegisterEvents();

    public UiText(IText source, int? maxWidth = null)
    {
        RegisterEvents();
        _source = source;
        if (maxWidth.HasValue)
            _lastExtents = new Rectangle(_lastExtents.X, _lastExtents.Y, maxWidth.Value, _lastExtents.Height);
    }

    void RegisterEvents()
    {
        On<BackendChangedEvent>(_ => _lastVersion = 0);
        On<LanguageChangedEvent>(_ => _lastVersion = 0); // Force a rebuild on next render
        On<UiScrollEvent>(OnScroll);
    }

    public int ScrollOffset // In pages
    {
        get => _scrollOffset;
        set => _scrollOffset = Math.Clamp(value, 0, MaxScrollOffset);
    }

    public int PageSize => _lastExtents.Height;
    public int MaxScrollOffset => Math.Max(0, _totalHeight - _lastExtents.Height);


    public override string ToString() => $"UiText source:\"{_source}\"";
    // public UiText Source(IText source) { _source = source; _lastVersion = 0; return this; }

    /// <summary>With the option for bigger letters the text is as big as possible, up to this height. Scrollable texts can always be big.</summary>
    public UiText Large(int maxHeight = int.MaxValue) { _maxLargeHeight = maxHeight; return this; }

    public UiText Scrollable() { _isScrollable = true; return this; }
    public UiText Filter(BlockId? filter) { _blockFilter = filter; return this; }
    public BlockId? BlockFilter
    {
        get => _blockFilter;
        set
        {
            if (_blockFilter == value)
                return;

            _blockFilter = value;
            _lastVersion = 0;
        }
    }

    void OnScroll(UiScrollEvent e)
    {
        if (!_isScrollable)
            return;

        ScrollOffset -= e.Delta * ScrollWheelSpeed;
    }

    static bool Fits(UiTextLine line, Vector2 size, int width) =>
        line.Width == 0 ? size.X - 1 <= width : line.Width - 1 + size.X - 1 <= width;

    static TextBlock Copy(TextBlock block, string text) => new(block.BlockId, text)
    {
        Alignment = block.Alignment,
        InkId = block.InkId,
        Style = block.Style,
        Scale = block.Scale,
        ArrangementFlags = block.ArrangementFlags & ~TextArrangementFlags.ForceNewLine
    };

    // The pieces of a word, each with the sign that ends it
    static List<string> SplitWord(TextBlock block)
    {
        var text = block.Text;
        if ((block.ArrangementFlags & TextArrangementFlags.NoWrap) != 0)
            return [text.Replace("|", "", StringComparison.Ordinal)];

        var pieces = new List<string>();
        int start = 0;
        for (int i = 0; i < text.Length - 1; i++)
        {
            if (text[i] is not ('|' or '-' or '/'))
                continue;

            pieces.Add(text[start..(i + 1)]);
            start = i + 1;
        }

        pieces.Add(text[start..]);
        return pieces;
    }

    static string Join(List<string> pieces, int start, int count, bool endsLine)
    {
        var text = string.Concat(pieces.Skip(start).Take(count));
        if (endsLine && text.EndsWith('|'))
            text = text[..^1] + "-";
        return text.Replace("|", "", StringComparison.Ordinal);
    }

    IEnumerable<UiTextLine> BuildLines(Rectangle extents, IEnumerable<TextBlock> blocks, float scale)
    {
        var textManager = Resolve<ITextManager>();

        var line = new UiTextLine(_isScrollable ? extents : null, true);
        foreach (var word in textManager.SplitBlocksToSingleWords(blocks))
        {
            var block = word;
            block.Scale = scale;

            // Long words can be broken after '-', '/' and '|'. The last one is only seen at the end of a line, where it turns
            // into a hyphen (MAIN.EXE 0x96c36). The German texts are full of them.
            var pieces = SplitWord(block);
            block.Text = Join(pieces, 0, pieces.Count, false);
            var size = textManager.Measure(block);

            while (pieces.Count > 1 && !Fits(line, size, extents.Width))
            {
                bool startsLine = (block.ArrangementFlags & TextArrangementFlags.ForceNewLine) != 0;
                if (startsLine)
                    break;

                int count = pieces.Count - 1;
                TextBlock head = null;
                Vector2 headSize = Vector2.Zero;
                for (; count > 0; count--)
                {
                    head = Copy(block, Join(pieces, 0, count, true));
                    headSize = textManager.Measure(head);
                    if (Fits(line, headSize, extents.Width))
                        break;
                }

                if (count == 0 && line.Width == 0)
                    break; // Not even the first piece fits into a whole line

                if (count > 0)
                {
                    line.Add(head, headSize);
                    pieces.RemoveRange(0, count);
                    block = Copy(block, Join(pieces, 0, pieces.Count, false));
                    size = textManager.Measure(block);
                }

                line.Justify(extents.Width);
                yield return line;
                line = new UiTextLine(_isScrollable ? extents : null, true);
            }

            bool forceNewLine = (block.ArrangementFlags & TextArrangementFlags.ForceNewLine) != 0;
            if (forceNewLine || line.Width > 0 && !Fits(line, size, extents.Width))
            {
                if (!forceNewLine && string.IsNullOrWhiteSpace(block.Text))
                    continue;
                if (!forceNewLine)
                    line.Justify(extents.Width);

                yield return line;
                line = new UiTextLine(_isScrollable ? extents : null, true);
            }

            line.Add(block, size);
        }
        yield return line;
    }

    List<UiTextLine> BuildLines(Rectangle extents, List<TextBlock> blocks)
    {
        if (_maxLargeHeight > 0 && ReadVar(V.Game.Ui.LargeText))
        {
            foreach (var scale in new[] { 1.5f, 1.25f })
            {
                var lines = BuildLines(extents, blocks, scale).ToList();
                if (lines.Sum(x => x.Height) <= _maxLargeHeight)
                    return lines;
            }
        }

        return BuildLines(extents, blocks, 1).ToList();
    }

    void Rebuild(Rectangle extents)
    {
        if (_source == null || extents == _lastExtents && _source.Version <= _lastVersion)
            return;

        _lastVersion = _source.Version;
        _lastExtents = extents;

        RemoveAllChildren();

        var filtered = _source.GetBlocks().Where(x => _blockFilter == null || x.BlockId == _blockFilter).ToList();
        _totalHeight = 0;
        foreach (var line in BuildLines(extents, filtered))
        {
            _totalHeight += line.Height;
            AttachChild(line);
        }

        if (_isScrollable && _totalHeight > extents.Height)
        {
            AttachChild(new ScrollBar(
                CommonColor.BlueGrey1,
                ScrollBarWidth,
                () => (_scrollOffset, _totalHeight, _lastExtents.Height)));
        }
        else _scrollOffset = 0;
    }

    public override Vector2 GetSize()
    {
        Rebuild(_lastExtents);

        Vector2 size = Vector2.Zero;
        foreach (var child in Children)
        {
            if (child is not IUiElement { IsActive: true } childElement)
                continue;

            var childSize = childElement.GetSize();
            if (childSize.X > size.X)
                size.X = childSize.X;

            size.Y += childSize.Y;
        }

        return size;
    }

    protected override int DoLayout<T>(Rectangle extents, int order, T context, LayoutFunc<T> func)
    {
        ArgumentNullException.ThrowIfNull(func);

        Rebuild(extents);

        int maxOrder = order;
        var offset = -_scrollOffset;
        foreach (var child in Children)
        {
            if (child is UiTextLine line)
            {
                var lineExtents = new Rectangle(extents.X, extents.Y + offset, extents.Width, line.Height);
                maxOrder = Math.Max(maxOrder, func(line, lineExtents, order + 1, context));
                offset += line.Height;
            }
            else if (child is ScrollBar scrollBar)
            {
                var scrollExtents = new Rectangle(extents.Right - scrollBar.Width, extents.Y, scrollBar.Width, extents.Height);
                maxOrder = Math.Max(maxOrder, func(scrollBar, scrollExtents, order + 1, context));
            }
        }

        return maxOrder;
    }
}
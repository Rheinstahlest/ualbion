using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UAlbion.Core;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui.Text;

public class UiTextLine : UiElement // Multiple TextChunks arranged on a line
{
    public int Width { get; private set; }
    public int Height { get; private set; } = 8;

    readonly Rectangle? _scissorRegion;
    TextAlignment _alignment;
    readonly List<(IUiElement Element, int Gap)> _words = [];
    readonly bool _isJustifiable;
    int _justifiedWidth;
    int _pendingGap;
    bool _isJoined;

    public UiTextLine(Rectangle? scissorRegion, bool isJustifiable = false)
    {
        _scissorRegion = scissorRegion;
        _isJustifiable = isJustifiable;
    }

    /// <summary>
    /// Spread the words of the line, so that it fills the whole width. Every line that was wrapped is shown like this
    /// in the text windows of the original, only the last line of a paragraph stays as it is.
    /// </summary>
    public void Justify(int width)
    {
        if (_isJustifiable && _alignment is TextAlignment.Left or TextAlignment.Justified)
            _justifiedWidth = width;
    }

    /// <summary>
    /// Add a new block to the line.
    /// </summary>
    /// <param name="block"></param>
    /// <param name="size"></param>
    public void Add(TextBlock block, Vector2 size)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (string.IsNullOrEmpty(block.Text))
            return;

        // Every text is measured with one pixel for its shadow, only the last one counts. Joined letters are measured without it.
        Width += (int)size.X - (Width > 0 && !_isJoined ? 1 : 0);
        _isJoined = block.IsJoined;
        Height = Math.Max(Height, (int)size.Y);
        _alignment = block.Alignment;

        if (_isJustifiable && _alignment is TextAlignment.Left or TextAlignment.Justified)
        {
            if (string.IsNullOrWhiteSpace(block.Text))
            {
                _pendingGap += (int)size.X - 1;
                return;
            }

            // Every word gets its own block, the spaces between them can be stretched
            var word = new UiTextBlock(block, _scissorRegion);
            _words.Add((word, _pendingGap));
            _pendingGap = 0;
            AttachChild(word);
            return;
        }

        var lastChild = Children.OfType<UiTextBlock>().LastOrDefault(x => x.IsActive);
        if(lastChild != null && block.IsMergeableWith(lastChild.Block))
        {
            lastChild.Block.Merge(block);
            lastChild.IsDirty = true;
        }
        else
        {
            AttachChild(new UiTextBlock(block, _scissorRegion));
        }
    }

    public override Vector2 GetSize()
    {
        var size = base.GetSize();
        return new Vector2(Math.Max(size.X, Width), Math.Max(size.Y, Height));
    }

    public override string ToString() =>
        "UiTextLine:[ " +
        string.Join("; ", Children.OfType<UiTextBlock>().Where(x => x.IsActive).Select(x => x.ToString()))
        + " ]";

    protected override int DoLayout<T>(Rectangle extents, int order, T context, LayoutFunc<T> func)
    {
        ArgumentNullException.ThrowIfNull(func);

        var lineExtents = _alignment switch
        {
            TextAlignment.Center => new Rectangle(extents.X + (extents.Width - Width) / 2, extents.Y, Width, Height),
            TextAlignment.Right => new Rectangle(extents.X + (extents.Width - Width), extents.Y, Width, Height),
            _ => new Rectangle(extents.X, extents.Y, Width, Height)
        };

        int maxOrder = order;
        int offset = 0;
        if (_words.Count > 0)
        {
            int gaps = _words.Count(x => x.Gap > 0);
            int extra = gaps == 0 || _justifiedWidth == 0 ? 0 : Math.Max(0, _justifiedWidth - (Width - 1 - _pendingGap));
            int gap = 0;
            foreach (var (word, space) in _words)
            {
                offset += space;
                if (space > 0)
                {
                    offset += extra * (gap + 1) / gaps - extra * gap / gaps;
                    gap++;
                }

                var size = word.GetSize();
                maxOrder = Math.Max(maxOrder, func(word,
                    new Rectangle(
                        lineExtents.X + offset,
                        (int)(lineExtents.Y + lineExtents.Height - size.Y),
                        (int)size.X,
                        (int)size.Y),
                    order + 1, context));
                offset += (int)size.X - 1; // The shadow of the last letter doesn't count
            }

            return maxOrder;
        }

        foreach (var child in Children)
        {
            if (child is not IUiElement { IsActive: true } chunk)
                continue;

            var size = chunk.GetSize();
            maxOrder = Math.Max(maxOrder, func(chunk,
                new Rectangle(
                    lineExtents.X + offset,
                    (int)(lineExtents.Y + lineExtents.Height - size.Y),
                    (int)size.X,
                    (int)size.Y),
                order + 1, context));
            offset += (int)size.X;
        }

        return maxOrder;
    }
}
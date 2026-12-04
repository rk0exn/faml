using System;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;

namespace WPFExtension.FAMLFramework;

/// <summary>Allows WPF's programmatic template factory to attach a Thumb to a Track.</summary>
public sealed class FamlTrack : Track, IAddChild
{
    void IAddChild.AddChild(object value)
    {
        if (value is not Thumb thumb || Thumb is not null)
            throw new InvalidOperationException("A FAML template Track supports one Thumb child.");
        Thumb = thumb;
    }

    void IAddChild.AddText(string text)
    {
        if (!string.IsNullOrWhiteSpace(text))
            throw new InvalidOperationException("Text is not supported inside a FAML template Track.");
    }
}

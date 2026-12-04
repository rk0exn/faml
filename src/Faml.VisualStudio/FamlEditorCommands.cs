using System;
using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Commanding;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Text.Editor.Commanding.Commands;
using Microsoft.VisualStudio.Utilities;

namespace Faml.VisualStudio
{
    /// <summary>
    /// Typing aids of the XML editor for FAML: <c>&gt;</c> at the end of a start tag inserts the end tag after the
    /// caret (<c>&lt;ResourceDictionary&gt;|&lt;/ResourceDictionary&gt;</c>), and Enter between a start tag and its end
    /// tag puts the end tag on its own line with the caret on an indented line between them.
    /// </summary>
    [Export(typeof(ICommandHandler))]
    [Name("FAML typing aids")]
    [ContentType(FamlContentTypes.Faml)]
    [TextViewRole(PredefinedTextViewRoles.Editable)]
    internal sealed class FamlTypingCommandHandler : IChainedCommandHandler<TypeCharCommandArgs>, IChainedCommandHandler<ReturnKeyCommandArgs>
    {
        public string DisplayName => "FAML typing aids";

        public CommandState GetCommandState(TypeCharCommandArgs args, Func<CommandState> nextCommandHandler) => nextCommandHandler();
        public CommandState GetCommandState(ReturnKeyCommandArgs args, Func<CommandState> nextCommandHandler) => nextCommandHandler();

        public void ExecuteCommand(TypeCharCommandArgs args, Action nextCommandHandler, CommandExecutionContext executionContext)
        {
            nextCommandHandler();   // the character is typed (and a completion item committed) first
            if (args.TypedChar != '>') return;
            var view = args.TextView;
            var caret = view.Caret.Position.BufferPosition;
            if (caret.Snapshot.TextBuffer != args.SubjectBuffer || caret.Position == 0) return;
            var snapshot = caret.Snapshot;
            string name = FamlMarkup.ClosingTagFor(snapshot.GetText(), caret.Position - 1);
            if (name == null) return;
            using (var edit = args.SubjectBuffer.CreateEdit())
            {
                edit.Insert(caret.Position, "</" + name + ">");
                edit.Apply();
            }
            // The caret stays between the tags.
            view.Caret.MoveTo(new SnapshotPoint(args.SubjectBuffer.CurrentSnapshot, caret.Position));
        }

        public void ExecuteCommand(ReturnKeyCommandArgs args, Action nextCommandHandler, CommandExecutionContext executionContext)
        {
            var view = args.TextView;
            if (!view.Selection.IsEmpty || view.Caret.Position.BufferPosition.Snapshot.TextBuffer != args.SubjectBuffer) { nextCommandHandler(); return; }
            var caret = view.Caret.Position.BufferPosition;
            string text = caret.Snapshot.GetText();
            int tagStart = FamlMarkup.ExpandableTagAt(text, caret.Position);
            if (tagStart < 0) { nextCommandHandler(); return; }
            int indentSize = view.Options.GetOptionValue(DefaultOptions.IndentSizeOptionId);
            int tabSize = view.Options.GetOptionValue(DefaultOptions.TabSizeOptionId);
            bool useTabs = !view.Options.GetOptionValue(DefaultOptions.ConvertTabsToSpacesOptionId);
            string newLine = view.Options.GetOptionValue(DefaultOptions.NewLineCharacterOptionId);
            var line = caret.GetContainingLine();
            if (line.LineBreakLength > 0) newLine = line.GetLineBreakText();
            else if (line.LineNumber > 0) newLine = caret.Snapshot.GetLineFromLineNumber(line.LineNumber - 1).GetLineBreakText();
            int outer = FamlMarkup.LineIndentation(text, tagStart, tabSize);
            string inner = FamlMarkup.Whitespace(outer + indentSize, tabSize, useTabs);
            using (var edit = args.SubjectBuffer.CreateEdit())
            {
                edit.Insert(caret.Position, newLine + inner + newLine + FamlMarkup.Whitespace(outer, tabSize, useTabs));
                edit.Apply();
            }
            view.Caret.MoveTo(new SnapshotPoint(args.SubjectBuffer.CurrentSnapshot, caret.Position + newLine.Length + inner.Length));
        }
    }

    [Export(typeof(ISmartIndentProvider))]
    [ContentType(FamlContentTypes.Faml)]
    internal sealed class FamlSmartIndentProvider : ISmartIndentProvider
    {
        public ISmartIndent CreateSmartIndent(ITextView textView) => new FamlSmartIndent(textView);
    }

    /// <summary>
    /// Automatic indentation for FAML (Enter, and the editor's format commands): one level inside the enclosing element,
    /// the start tag's level for an end tag, under the first attribute for a start tag continued on the next line.
    /// </summary>
    internal sealed class FamlSmartIndent : ISmartIndent
    {
        private readonly ITextView _view;
        public FamlSmartIndent(ITextView view) => _view = view;

        public int? GetDesiredIndentation(ITextSnapshotLine line)
        {
            int indentSize = _view.Options.GetOptionValue(DefaultOptions.IndentSizeOptionId);
            int tabSize = _view.Options.GetOptionValue(DefaultOptions.TabSizeOptionId);
            return FamlMarkup.DesiredIndentation(line.Snapshot.GetText(), line.Start.Position, indentSize, tabSize);
        }

        public void Dispose() { }
    }
}

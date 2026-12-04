using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.ComponentModel.Composition;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.Language.Intellisense.AsyncCompletion;
using Microsoft.VisualStudio.Language.Intellisense.AsyncCompletion.Data;
using Microsoft.VisualStudio.Core.Imaging;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Text.Adornments;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Utilities;

namespace Faml.VisualStudio
{
    /// <summary>Tracks document text views by buffer, so the XAML pane of a FAML preview (whatever content type the designer gives it) can be found.</summary>
    [Export(typeof(IWpfTextViewCreationListener))]
    [ContentType("text")]
    [TextViewRole(PredefinedTextViewRoles.Document)]
    internal sealed class FamlPreviewXamlViewTracker : IWpfTextViewCreationListener
    {
        private static readonly Dictionary<ITextBuffer, ITextView> Views = new Dictionary<ITextBuffer, ITextView>();

        public void TextViewCreated(IWpfTextView textView)
        {
            var buffer = textView.TextDataModel.DocumentBuffer;
            Views[buffer] = textView;
            textView.Closed += (s, e) => { if (Views.TryGetValue(buffer, out var v) && v == textView) Views.Remove(buffer); };
        }

        public static ITextView ViewOf(ITextBuffer buffer) => buffer != null && Views.TryGetValue(buffer, out var view) && !view.IsClosed ? view : null;
    }

    [Export(typeof(IAsyncCompletionSourceProvider))]
    [Name("FAML completion")]
    [ContentType(FamlContentTypes.Faml)]
    internal sealed class FamlCompletionSourceProvider : IAsyncCompletionSourceProvider
    {
        [Import] internal IAsyncCompletionBroker Broker = null;

        public IAsyncCompletionSource GetOrCreate(ITextView textView) =>
            textView.Properties.GetOrCreateSingletonProperty(() => new FamlCompletionSource());
    }

    /// <summary>
    /// IntelliSense for FAML: element names (with the parent's property elements), attributes and end tags, from the
    /// project's WPF types (<see cref="FamlBuiltInCompletion"/>, <see cref="FamlTypeCatalog"/>). Inside FAML-only syntax
    /// (<c>@xmlns ...</c>, <c>@!Binding(...)!</c>) no items are offered.
    /// </summary>
    internal sealed class FamlCompletionSource : IAsyncCompletionSource
    {




        public CompletionStartData InitializeCompletion(CompletionTrigger trigger, SnapshotPoint triggerLocation, CancellationToken token)
        {
            if (trigger.Reason == CompletionTriggerReason.Insertion && !(char.IsLetter(trigger.Character) || "<:/ \".{".IndexOf(trigger.Character) >= 0))
                return CompletionStartData.DoesNotParticipateInCompletion;
            var conversion = FamlDocumentState.For(triggerLocation.Snapshot.TextBuffer).Get(triggerLocation.Snapshot, out _);
            if (conversion != null && !conversion.IsVerbatim(Math.Max(0, triggerLocation.Position - 1)))
                return CompletionStartData.DoesNotParticipateInCompletion;
            var kind = FamlBuiltInCompletion.Classify(triggerLocation.Snapshot.GetText(), triggerLocation.Position, out _);
            if (kind == FamlCompletionKind.None) return CompletionStartData.DoesNotParticipateInCompletion;
            return new CompletionStartData(CompletionParticipation.ProvidesItems, WordAround(triggerLocation));
        }

        public Task<CompletionContext> GetCompletionContextAsync(IAsyncCompletionSession session, CompletionTrigger trigger, SnapshotPoint triggerLocation, SnapshotSpan applicableToSpan, CancellationToken token)
        {
            var snapshot = triggerLocation.Snapshot;
            string text = snapshot.GetText();
            int position = triggerLocation.Position;
            string typed = applicableToSpan.GetText();
            var conversion = FamlDocumentState.For(snapshot.TextBuffer).Get(snapshot, out _);
            string path = FamlDocumentState.PathOf(snapshot.TextBuffer);
            // The catalog may read the project's reference assemblies the first time: off the UI thread.
            return Task.Run(() =>
            {
                var kind = FamlBuiltInCompletion.Classify(text, position, out var elementName, out var parentName);
                if (kind == FamlCompletionKind.None) return CompletionContext.Empty;
                var catalog = FamlTypeCatalog.ForDocument(path);
                var namespaces = FamlMarkup.Namespaces(conversion?.Xaml ?? text);
                if (!namespaces.ContainsKey("")) namespaces[""] = FamlTypeCatalog.Presentation;
                var names = FamlBuiltInCompletion.Items(kind, elementName, parentName, typed, catalog, namespaces);
                // An end tag is completed with its '>' (unless one follows already).
                int end = applicableToSpan.End.Position;
                string suffix = kind == FamlCompletionKind.EndTag && !(end < text.Length && text[end] == '>') ? ">" : "";
                var items = names.Select(name => new CompletionItem(name, this, null, ImmutableArray<CompletionFilter>.Empty, "", name + suffix, name, name, ImmutableArray<ImageElement>.Empty)).ToImmutableArray();
                return items.IsEmpty ? CompletionContext.Empty : new CompletionContext(items);
            }, token);
        }

        public async Task<object> GetDescriptionAsync(IAsyncCompletionSession session, CompletionItem item, CancellationToken token)
        {
            if (item.Source == null || item.Source == this) return null;
            try { return await item.Source.GetDescriptionAsync(session, item, token); }
            catch (Exception) { return null; }
        }

        private static SnapshotSpan WordAround(SnapshotPoint point)
        {
            var snapshot = point.Snapshot;
            int start = point.Position, end = point.Position;
            bool IsWord(char c) => char.IsLetterOrDigit(c) || c == '_' || c == '.' || c == '-' || c == ':';
            while (start > 0 && IsWord(snapshot[start - 1])) start--;
            while (end < snapshot.Length && IsWord(snapshot[end])) end++;
            return new SnapshotSpan(snapshot, start, end - start);
        }
    }
}

using System;
using System.ComponentModel;
using System.Globalization;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace WPFExtension.FAMLFramework
{
    /// <summary>
    /// Run-time helpers of the code FAML generates for F# (FamlBackend=wpf-fsharp). F# has no partial or nested classes,
    /// so the helpers the C# backend generates into each class live here; they behave the same. Not meant to be called
    /// by hand: the API follows the generated code.
    /// </summary>
    public static class FamlRuntime
    {
        /// <summary>StaticResource: the enclosing objects' dictionaries (innermost last in <paramref name="scopes"/>),
        /// then the application and the theme (system) resources, as XAML resolves it.</summary>
        public static object FindResource(object key, params object[] scopes)
        {
            object value;
            if (TryFindLocalResource(key, scopes, out value)) return value;
            var current = Application.Current;
            if (current != null && current.Resources.Contains(key)) return current.Resources[key];
            value = new FrameworkElement().TryFindResource(key);
            if (value != null) return value;
            throw new ResourceReferenceKeyNotFoundException("FAML static resource was not found: " + key, key);
        }

        /// <summary>StaticResource in a faml:Async dictionary built in the background: only the dictionary being built.</summary>
        public static object FindLocalResource(object key, params object[] scopes)
        {
            object value;
            if (TryFindLocalResource(key, scopes, out value)) return value;
            throw new ResourceReferenceKeyNotFoundException("FAML static resource was not found: " + key, key);
        }

        static bool TryFindLocalResource(object key, object[] scopes, out object value)
        {
            for (int i = scopes.Length - 1; i >= 0; i--)
            {
                ResourceDictionary d;
                var fe = scopes[i] as FrameworkElement;
                var fce = scopes[i] as FrameworkContentElement;
                var app = scopes[i] as Application;
                var style = scopes[i] as Style;
                var template = scopes[i] as FrameworkTemplate;
                if (fe != null) d = fe.Resources;
                else if (fce != null) d = fce.Resources;
                else if (app != null) d = app.Resources;
                else if (style != null) d = style.Resources;
                else if (template != null) d = template.Resources;
                else d = scopes[i] as ResourceDictionary;
                if (d != null && d.Contains(key)) { value = d[key]; return true; }
            }
            value = null;
            return false;
        }

        /// <summary>ISupportInitialize.BeginInit for objects whose type the build did not know.</summary>
        public static void BeginInit(object instance) { var init = instance as ISupportInitialize; if (init != null) init.BeginInit(); }
        /// <summary>ISupportInitialize.EndInit for objects whose type the build did not know.</summary>
        public static void EndInit(object instance) { var init = instance as ISupportInitialize; if (init != null) init.EndInit(); }

        /// <summary>faml:Defer: builds the subtree after the first frame (dispatcher Background priority), or at once when its
        /// TabItem is selected earlier. FAML_DEFER=0 builds it immediately.</summary>
        public static void Defer(DependencyObject owner, Action build) { new Deferred(owner, build); }

        sealed class Deferred
        {
            static readonly bool Disabled = Environment.GetEnvironmentVariable("FAML_DEFER") == "0";
            readonly Action _build;
            readonly TabItem _item;
            bool _done;
            public Deferred(DependencyObject owner, Action build)
            {
                _build = build;
                if (Disabled) { Run(); return; }
                _item = owner as TabItem;
                if (_item != null)
                {
                    if (_item.IsSelected) { Run(); return; }
                    _item.AddHandler(Selector.SelectedEvent, new RoutedEventHandler(OnSelected));
                }
                owner.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(Run));
            }
            void OnSelected(object sender, RoutedEventArgs e) { if (e.OriginalSource == _item) Run(); }
            void Run()
            {
                if (_done) return;
                _done = true;
                if (_item != null) _item.RemoveHandler(Selector.SelectedEvent, new RoutedEventHandler(OnSelected));
                _build();
            }
        }

        /// <summary>Template factory initializer: a delegate stored on a FrameworkElementFactory, run on each instance the
        /// template creates (collections, Resources, CLR properties and events of template elements).</summary>
        public static readonly DependencyProperty InitProperty = DependencyProperty.RegisterAttached(
            "FamlInit", typeof(Action<DependencyObject>), typeof(FamlRuntime), new PropertyMetadata(null, InitChanged));

        static void InitChanged(DependencyObject instance, DependencyPropertyChangedEventArgs e)
        {
            var init = e.NewValue as Action<DependencyObject>;
            if (init != null) init(instance);
        }

        /// <summary>A literal for a property of a type the build did not know: converted at run time to the property's type
        /// (the getter, never invoked, gives the type).</summary>
        public static T Literal<T>(Func<T> property, string text) { return (T)Convert(typeof(T), text, null); }

        /// <summary>A literal for a dependency property whose owner the build did not know.</summary>
        public static object PropertyValue(DependencyProperty property, string text) { return Convert(property.PropertyType, text, property); }

        static object Convert(Type type, string text, DependencyProperty property)
        {
            if (type == typeof(string) || type == typeof(object)) return text;
            type = Nullable.GetUnderlyingType(type) ?? type;
            string value = text.Trim();
            if (type.IsEnum) return Enum.Parse(type, value, true);
            if (type == typeof(bool)) return bool.Parse(value);
            if (type == typeof(int)) return int.Parse(value, NumberStyles.Integer, CultureInfo.InvariantCulture);
            if (type == typeof(double))
            {
                double number;
                if (string.Equals(value, "Auto", StringComparison.OrdinalIgnoreCase)) return double.NaN;
                if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out number)) return number;
            }
            TypeConverter converter = null;
            if (property != null)
            {
                var descriptor = TypeDescriptor.GetProperties(property.OwnerType)[property.Name];
                if (descriptor != null && descriptor.PropertyType == type && descriptor.Converter.CanConvertFrom(typeof(string))) converter = descriptor.Converter;
            }
            if (converter == null) converter = TypeDescriptor.GetConverter(type);
            if (!converter.CanConvertFrom(typeof(string))) throw new NotSupportedException("FAML cannot convert '" + text + "' to " + type.FullName + ".");
            return converter.ConvertFromInvariantString(text);
        }
    }

    /// <summary>A resource dictionary whose <see cref="FamlLazy"/> entries are created on first lookup and then cached.</summary>
    public sealed class FamlResources : ResourceDictionary
    {
        protected override void OnGettingValue(object key, ref object value, out bool canCache)
        {
            var lazy = value as FamlLazy;
            if (lazy == null) { base.OnGettingValue(key, ref value, out canCache); return; }   // also BAML entries of merged Source dictionaries
            value = lazy.Create();
            canCache = true;
        }
    }

    /// <summary>A resource built on first lookup; in a faml:Async dictionary, the background-built entry when it is ready.</summary>
    public sealed class FamlLazy
    {
        readonly Func<object> _create;
        readonly FamlAsyncResources _async;
        readonly int _prebuilt;
        public FamlLazy(Func<object> create) : this(null, -1, create) { }
        public FamlLazy(FamlAsyncResources async, int prebuilt, Func<object> create) { _async = async; _prebuilt = prebuilt; _create = create; }
        public object Create()
        {
            if (_async == null || _prebuilt < 0) return _create();
            var value = _async.Take(_prebuilt);
            if (value != null) return value;
            value = _create();
            _async.Settle(value);
            return value;
        }
    }

    /// <summary>
    /// faml:Async on Application.Resources: a background thread builds the dictionary's entries in document order, freezes
    /// or seals each one and hands it over by index; the UI thread's lazy dictionary takes an entry when it is ready and
    /// otherwise builds it itself (and freezes or seals it the same way). FAML_ASYNC=0 disables the background builder.
    /// </summary>
    public sealed class FamlAsyncResources
    {
        readonly object[] _prebuilt;
        bool _started;
        public FamlAsyncResources(int count) { _prebuilt = new object[count]; }

        public void Start(Action build)
        {
            if (_started || Environment.GetEnvironmentVariable("FAML_ASYNC") == "0") return;
            _started = true;
            var thread = new Thread(delegate ()
            {
                try { build(); }
                catch (Exception) { }
            });
            thread.IsBackground = true;
            thread.Name = "FAML resources";
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }

        public void Offer(int index, object value)
        {
            try { Detach(value); }
            catch (Exception) { return; }
            Volatile.Write(ref _prebuilt[index], value);
        }

        public object Take(int index) { return index < 0 ? null : Interlocked.Exchange(ref _prebuilt[index], null); }

        // An entry built on the UI thread is frozen or sealed like a prebuilt one, so it behaves the same whichever thread built it.
        public void Settle(object value) { try { Detach(value); } catch (Exception) { } }

        static void Detach(object value)
        {
            var dictionary = value as ResourceDictionary;
            if (dictionary != null)
            {
                foreach (var merged in dictionary.MergedDictionaries) Detach(merged);
                foreach (var key in dictionary.Keys) Detach(dictionary[key]);
                return;
            }
            var freezable = value as Freezable;
            if (freezable != null) { if (!freezable.IsFrozen) freezable.Freeze(); return; }
            var style = value as Style;
            if (style != null)
            {
                if (style.BasedOn != null) Detach(style.BasedOn);
                DetachSetters(style.Setters);
                foreach (var trigger in style.Triggers) DetachTrigger(trigger);
                Detach(style.Resources);
                style.Seal();
                return;
            }
            var template = value as FrameworkTemplate;
            if (template != null)
            {
                Detach(template.Resources);
                var control = template as ControlTemplate;
                if (control != null) foreach (var trigger in control.Triggers) DetachTrigger(trigger);
                var data = template as DataTemplate;
                if (data != null) foreach (var trigger in data.Triggers) DetachTrigger(trigger);
                template.Seal();
                return;
            }
            var owned = value as DispatcherObject;
            if (owned != null && owned.Dispatcher != null) throw new NotSupportedException("faml:Async resources must be Freezables, styles or templates.");
        }

        static void DetachSetters(SetterBaseCollection setters)
        {
            foreach (var setterBase in setters)
            {
                var setter = setterBase as Setter;
                if (setter != null) { if (setter.Value != null) Detach(setter.Value); }
                else throw new NotSupportedException(setterBase.GetType().Name);   // EventSetter: bound to an instance
            }
        }

        static void DetachTrigger(TriggerBase trigger)
        {
            var t = trigger as Trigger;
            var dt = trigger as DataTrigger;
            var mt = trigger as MultiTrigger;
            var mdt = trigger as MultiDataTrigger;
            if (t != null) DetachSetters(t.Setters);
            else if (dt != null) DetachSetters(dt.Setters);
            else if (mt != null) DetachSetters(mt.Setters);
            else if (mdt != null) DetachSetters(mdt.Setters);
            foreach (var action in trigger.EnterActions) DetachAction(action);
            foreach (var action in trigger.ExitActions) DetachAction(action);
            var et = trigger as EventTrigger;
            if (et != null) foreach (var action in et.Actions) DetachAction(action);
        }

        static void DetachAction(TriggerAction action)
        {
            var begin = action as BeginStoryboard;
            if (begin != null) { if (begin.Storyboard != null) begin.Storyboard.Freeze(); return; }
            if (!(action is ControllableStoryboardAction)) throw new NotSupportedException(action.GetType().Name);
        }
    }
}

using System.Collections.Generic;
using System.Globalization;
using System.ComponentModel;
using System.Resources;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace WinTweaker.Services
{
    /// <summary>
    /// Singleton localization service. Supports live language switching via INotifyPropertyChanged
    /// and registration of UI elements for immediate text updates.
    /// </summary>
    public sealed class LocalizationService : INotifyPropertyChanged
    {
        public static readonly LocalizationService Instance = new LocalizationService();

        private readonly ResourceManager _resourceManager;
        private readonly ResourceManager _uiResourceManager;
        private CultureInfo _currentCulture;
        private readonly List<LocalizationBinding> _bindings = new();
        private readonly object _bindingsLock = new();

        private const string ResourceBaseName = "WinTweaker.Resources.Strings";
        private const string UiResourceBaseName = "WinTweaker.Resources.Ui";

        private LocalizationService()
        {
            _resourceManager = new ResourceManager(ResourceBaseName, typeof(LocalizationService).Assembly);
            _uiResourceManager = new ResourceManager(UiResourceBaseName, typeof(LocalizationService).Assembly);
            _currentCulture = CultureInfo.CurrentUICulture;
            if (_currentCulture.Name != "en-US" && _currentCulture.Name != "ar" && _currentCulture.Name != "he")
                _currentCulture = new CultureInfo("en-US");
        }

        public CultureInfo CurrentCulture
        {
            get => _currentCulture;
            set
            {
                if (_currentCulture.Name == value?.Name)
                    return;
                _currentCulture = value ?? new CultureInfo("en-US");
                CultureInfo.CurrentUICulture = _currentCulture;
                RefreshAllBindings();
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
            }
        }

        /// <summary>Gets whether the current language is RTL (Arabic or Hebrew).</summary>
        public bool IsRightToLeft => _currentCulture.Name == "ar" || _currentCulture.Name == "he";

        public FlowDirection FlowDirection => IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

        public string this[string key]
        {
            get
            {
                if (string.IsNullOrEmpty(key))
                    return string.Empty;
                try
                {
                    // Ui.resx holds the plain-language texts and wins over the older Strings.resx.
                    var value = _uiResourceManager.GetString(key, _currentCulture)
                                ?? _resourceManager.GetString(key, _currentCulture);
                    return value ?? $"[{key}]";
                }
                catch
                {
                    return $"[{key}]";
                }
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        /// <summary>Register a target for live updates when culture changes.</summary>
        public void RegisterBinding(DependencyObject target, DependencyProperty property, string key)
        {
            if (target == null || string.IsNullOrEmpty(key))
                return;
            lock (_bindingsLock)
            {
                if (_bindings.Count > 0 && _bindings.Count % 500 == 0)
                    _bindings.RemoveAll(b => !b.Target.TryGetTarget(out _));
                _bindings.Add(new LocalizationBinding(target, property, key));
            }
        }

        private void RefreshAllBindings()
        {
            lock (_bindingsLock)
            {
                _bindings.RemoveAll(b => !b.Target.TryGetTarget(out _));
                foreach (var b in _bindings)
                {
                    try
                    {
                        if (b.Target.TryGetTarget(out var d) && d.DispatcherQueue.HasThreadAccess)
                            d.SetValue(b.Property, this[b.Key]);
                    }
                    catch
                    {
                        // Ignore stale or disposed targets
                    }
                }
            }
        }

        public void SetCultureFromLanguageTag(string languageTag)
        {
            try
            {
                var culture = languageTag switch
                {
                    "ar" => new CultureInfo("ar"),
                    "he" => new CultureInfo("he"),
                    _ => new CultureInfo("en-US")
                };
                CurrentCulture = culture;
            }
            catch
            {
                try { _currentCulture = new CultureInfo("en-US"); } catch { }
            }
        }

        private sealed class LocalizationBinding
        {
            public System.WeakReference<DependencyObject> Target { get; }
            public DependencyProperty Property { get; }
            public string Key { get; }

            public LocalizationBinding(DependencyObject target, DependencyProperty property, string key)
            {
                Target = new System.WeakReference<DependencyObject>(target);
                Property = property;
                Key = key;
            }
        }
    }
}

using System;
using System.Reflection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Markup;
using WinTweaker.Services;

namespace WinTweaker.Markup
{
    /// <summary>
    /// Markup extension for localized strings. Usage: {markup:Loc Key=Nav_Home}
    /// Updates automatically when the app language changes.
    /// </summary>
    [MarkupExtensionReturnType(ReturnType = typeof(string))]
    public sealed class LocExtension : MarkupExtension
    {
        public string Key { get; set; } = string.Empty;

        protected override object ProvideValue(IXamlServiceProvider serviceProvider)
        {
            if (string.IsNullOrEmpty(Key))
                return string.Empty;

            var service = LocalizationService.Instance;
            var value = service[Key];

            try
            {
                if (serviceProvider.GetService(typeof(IProvideValueTarget)) is IProvideValueTarget provideTarget &&
                    provideTarget.TargetObject is DependencyObject target)
                {
                    // WinUI 3 hands us a ProvideValueTargetProperty (name + declaring type), not the DependencyProperty itself.
                    DependencyProperty? property = provideTarget.TargetProperty as DependencyProperty;
                    if (property == null && provideTarget.TargetProperty is ProvideValueTargetProperty info)
                        property = ResolveDependencyProperty(info.DeclaringType, info.Name);

                    if (property != null)
                        service.RegisterBinding(target, property, Key);
                }
            }
            catch
            {
                // No live update for this control; the page is re-created on language change anyway.
            }

            return value;
        }

        private static DependencyProperty? ResolveDependencyProperty(Type? declaringType, string? name)
        {
            if (declaringType == null || string.IsNullOrEmpty(name))
                return null;
            const BindingFlags flags = BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy;
            return declaringType.GetProperty(name + "Property", flags)?.GetValue(null) as DependencyProperty
                ?? declaringType.GetField(name + "Property", flags)?.GetValue(null) as DependencyProperty;
        }
    }
}

using System;
using System.Windows.Markup;

namespace Dako.Controls;

[MarkupExtensionReturnType(typeof(string))]
internal sealed class LocalizedExtension(string key) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider serviceProvider) => ShellStrings.Text(key);
}

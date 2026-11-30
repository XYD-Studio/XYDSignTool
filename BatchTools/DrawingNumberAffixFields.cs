using System;
using System.Windows;
using System.Windows.Controls;

namespace XYDSignTool
{
    internal sealed class DrawingNumberAffixFields : WrapPanel
    {
        private readonly TextBox _prefix;
        private readonly TextBox _suffix;

        internal event Action Changed;
        internal bool HasText => _prefix.Text.Length > 0 || _suffix.Text.Length > 0;

        internal DrawingNumberAffixFields()
        {
            Margin = new Thickness(0, 4, 0, 0);
            _prefix = AddField("图号前缀");
            _suffix = AddField("图号后缀");
        }

        internal string Apply(string original)
        {
            return string.IsNullOrWhiteSpace(original) ? original : _prefix.Text + original + _suffix.Text;
        }

        private TextBox AddField(string label)
        {
            Children.Add(new TextBlock
            {
                Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0)
            });
            var field = new TextBox { Width = 120, Margin = new Thickness(0, 0, 10, 0) };
            System.Windows.Automation.AutomationProperties.SetName(field, label);
            field.TextChanged += (s, e) => Changed?.Invoke();
            Children.Add(field);
            return field;
        }
    }
}

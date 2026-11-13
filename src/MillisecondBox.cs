// SPDX-License-Identifier: MIT
using System;
using System.Globalization;
using System.Windows.Forms;
namespace Lifium
{
    internal sealed class MillisecondBox : TextBox
    {
        private decimal lastValue = 100;
        internal event EventHandler ValueChanged;
        internal MillisecondBox() { BorderStyle = BorderStyle.FixedSingle; }
        internal bool IsValid { get { int parsed; return int.TryParse(Text, NumberStyles.None, CultureInfo.InvariantCulture, out parsed) && parsed > 0; } }
        internal decimal Value {
            get { return IsValid ? decimal.Parse(Text, CultureInfo.InvariantCulture) : lastValue; }
            set { lastValue=value; Text=value.ToString(CultureInfo.InvariantCulture); }
        }
        protected override void OnTextChanged(EventArgs e) {
            base.OnTextChanged(e);
            if (IsValid) { lastValue=decimal.Parse(Text, CultureInfo.InvariantCulture); if (ValueChanged!=null) ValueChanged(this,e); }
        }
    }
}

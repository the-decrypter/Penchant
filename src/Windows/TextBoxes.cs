using System;
using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace Penchant.Windows
{
    static class TextBoxes
    {
        /// <summary>Whether typing would land in a text box right now. Never true for a password box.</summary>
        public static bool Focused()
        {
            try
            {
                var e = AutomationElement.FocusedElement;
                if (e == null) return false;
                var at = e.Current;
                if (at.IsPassword || !at.IsEnabled) return false;
                object pattern;
                bool edit = at.ControlType == ControlType.Edit;
                if (e.TryGetCurrentPattern(ValuePattern.Pattern, out pattern))
                {
                    bool fixedText = ((ValuePattern)pattern).Current.IsReadOnly;
                    if (fixedText) return false;
                    if (edit || at.ControlType == ControlType.Document || at.ControlType == ControlType.ComboBox) return true;
                }
                if (!edit && at.ControlType != ControlType.Document || !e.TryGetCurrentPattern(TextPattern.Pattern, out pattern)) return false;
                object locked = ((TextPattern)pattern).DocumentRange.GetAttributeValue(TextPattern.IsReadOnlyAttribute);
                return locked is bool ? !(bool)locked : edit;
            }
            catch (ElementNotAvailableException) { return false; }      // it closed meanwhile
            catch (COMException) { return false; }
            catch (InvalidOperationException) { return false; }
            catch (TimeoutException) { return false; }
            catch (ArgumentException) { return false; }
            catch (UnauthorizedAccessException) { return false; }       // runs as administrator
        }
    }
}

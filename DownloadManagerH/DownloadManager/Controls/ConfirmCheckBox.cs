using System.Windows;
using System.Windows.Controls;

namespace DownloadManagerH.Controls;

/// <summary>A confirmation/selection checkbox, not a suite-wide setting switch.</summary>
public sealed class ConfirmCheckBox : CheckBox
{
    static ConfirmCheckBox()
    {
        // H.UI intentionally coerces ordinary CheckBox controls to switches.
        // Preserve this subtype's explicit, accessible LTR checkmark template.
        TemplateProperty.OverrideMetadata(typeof(ConfirmCheckBox),
            new FrameworkPropertyMetadata(null, null, (_, template) => template));
    }
}

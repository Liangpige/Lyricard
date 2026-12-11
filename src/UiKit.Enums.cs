using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Amc
{
    public enum UiTone
    {
        Info,
        Ok,
        Warn,
        Danger
    }

    /// <summary>Which visual weight a button gets.</summary>
    public enum UiButtonKind
    {
        Primary,
        Ghost,
        Quiet,
        Danger
    }
}

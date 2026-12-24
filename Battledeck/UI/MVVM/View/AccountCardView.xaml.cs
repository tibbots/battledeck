using Battledeck.Backend.Entity;
using Battledeck.UI.MVVM.ViewModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Battledeck.UI.MVVM.View
{
    /// <summary>
    /// Interaction logic for AccountCardView.xaml
    /// </summary>
    public partial class AccountCardView : UserControl
    {
        public AccountCardView()
        {
            InitializeComponent();
        }

        /// <summary>
        ///     Drops the second press of a double-click. On delete it would confirm what the
        ///     first press only armed, before anybody could read the question.
        /// </summary>
        private void IgnoreDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (e.ClickCount > 1) e.Handled = true;
        }

        /// <summary>The same for a held Enter, which clicks again with every repeat.</summary>
        private void IgnoreKeyRepeat(object sender, KeyEventArgs e)
        {
            if (e.IsRepeat) e.Handled = true;
        }
    }
}

using System.Windows;

namespace Battledeck.UI.MVVM.View
{
    /// <summary>
    ///     Interaction logic for RunGuide.xaml
    /// </summary>
    public partial class RunGuide : Window
    {
        /// <summary>
        ///     Above this a height change is a question appearing, below it a detail line -
        ///     and a detail line must not make the window jump.
        /// </summary>
        private const double QuestionHeight = 60;

        public RunGuide()
        {
            InitializeComponent();
            DialogBounds.FitToMainWindow(this);

            // THE RUN STARTS ON Loaded AND NOT IN THE VIEW MODEL'S CONSTRUCTOR, and that is the
            // whole reason this file has a line in it at all. The first thing the run does is
            // wait for a human to bring the game to the front - so there has to be a window on
            // screen telling them to, and at construction time there is not one yet.
            Loaded += (_, _) =>
            {
                if (DataContext is RunGuideViewModel guide) guide.Start();
            };

            Closing += (_, e) => (DataContext as RunGuideBase)?.OnWindowClosing(e);

            // Runs before the filtered list is laid out, so the height kept is the full list's:
            // the window must not jump while somebody types.
            AccountSearchBox.TextChanged += (_, _) =>
            {
                AccountList.MinHeight = AccountList.ActualHeight;
                AccountList.ScrollToTop();
            };

            // SizeToContent grows downwards only, and the account list would push the Cancel
            // button off a 1080p screen. CenterOwner does not compute again.
            SizeChanged += (_, change) =>
            {
                var grown = change.NewSize.Height - change.PreviousSize.Height;
                if (IsLoaded && Math.Abs(grown) > QuestionHeight) Top -= grown / 2;
            };
        }

        private void NewPasswordChanged(object sender, RoutedEventArgs e)
        {
            if (DataContext is RunGuideViewModel guide) guide.NewPassword = NewPasswordBox.Password;
        }
    }
}

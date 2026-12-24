using System.Collections;
using System.Reflection;
using System.Resources;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Battledeck.Backend.Entity;
using Battledeck.Backend.Gateway;
using Battledeck.Backend.Texts;
using Battledeck.UI.MVVM.View;
using Battledeck.UI.MVVM.ViewModel;
using Xunit;

namespace Battledeck.Tests
{
    /// <summary>
    ///     Loads every compiled XAML of the application once.
    ///     <para>
    ///         <b>This test exists because of an incident, and the incident is the whole
    ///         argument.</b> A comment in <c>MainWindow.xaml</c> lost its opening
    ///         <c>&lt;!--</c>; the text then stood as content in the <c>StackPanel</c> of the
    ///         tab bar. The build reported <c>0 errors</c>, an XML parser would have said
    ///         nothing either - <c>--&gt;</c> without <c>&lt;!--</c> is valid text content -
    ///         and even the BAML compiled. Only loading it threw a
    ///         <c>XamlParseException</c>, and the application no longer started at all.
    ///     </para>
    ///     <para>
    ///         Which is why this loads the <b>compiled BAML</b> and not the <c>.xaml</c>
    ///         source. Parsing the markup with <c>XamlReader</c> would be easier - no
    ///         <c>Application</c>, no code-behind - but it would test something else than what
    ///         ships.
    ///     </para>
    ///     <para>
    ///         The rule it replaces reads "after every XAML change the app must be started
    ///         once". That rule depends on somebody remembering it.
    ///     </para>
    /// </summary>
    public class XamlLoadsTests
    {
        /// <summary>
        ///     What the one run on the UI thread found. One run for every fact in this class,
        ///     because an <see cref="Application" /> is a singleton per AppDomain - a second one
        ///     throws - and the gateway singleton belongs to the thread that first touched it.
        /// </summary>
        private static readonly Lazy<UiRun> Ui = new(RunOnUiThread);

        private sealed record UiRun(
            List<string> Failures,
            List<string> Loaded,
            Exception? DeleteEntry,
            Exception? AccountQuestion,
            Exception? AccountSearch,
            Exception? NewAccount,
            Exception? DeleteKeyRepeat,
            Exception? EmailChange,
            Exception? AccountInUse,
            Exception? GuideClosing
        );

        private static UiRun RunOnUiThread()
        {
            var failures = new List<string>();
            var loaded = new List<string>();
            Exception? deleteEntry = null;
            Exception? accountQuestion = null;
            Exception? accountSearch = null;
            Exception? newAccount = null;
            Exception? deleteKeyRepeat = null;
            Exception? emailChange = null;
            Exception? accountInUse = null;
            Exception? guideClosing = null;

            Sta.Run(() =>
            {
                // Exactly what the generated entry point does, minus Run(): it loads app.xaml
                // and with it the ten theme dictionaries it merges. If one of those is broken
                // this line throws, and the test fails on it rather than on the first view
                // that happens to reference a style out of it.
                var app = new App();
                app.InitializeComponent();

                var merged = MergedSources();

                foreach (var component in ComponentPaths())
                {
                    // app.xaml is already loaded, the theme dictionaries with it. Loading one
                    // of those a second time on its own would fail for a reason that is not a
                    // defect: BattlenetComboBoxTheme references the ScrollViewer theme through
                    // StaticResource, and StaticResource only sees what was merged before it.
                    if (component == "app.xaml" || merged.Contains(component)) continue;

                    try
                    {
                        Application.LoadComponent(
                            new Uri($"/Battledeck;component/{component}", UriKind.Relative));
                        loaded.Add(component);
                    }
                    catch (Exception e)
                    {
                        failures.Add($"{component}: {e.GetBaseException().Message}");
                    }
                }

                deleteEntry = Record.Exception(CheckDeleteEntry);
                accountQuestion = Record.Exception(CheckAccountQuestion);
                accountSearch = Record.Exception(CheckAccountSearch);
                newAccount = Record.Exception(CheckNewAccount);
                deleteKeyRepeat = Record.Exception(CheckDeleteKeyRepeat);
                emailChange = Record.Exception(CheckEmailChange);
                accountInUse = Record.Exception(CheckAccountInUse);
                guideClosing = Record.Exception(CheckGuideClosing);
            });

            return new UiRun(
                failures,
                loaded,
                deleteEntry,
                accountQuestion,
                accountSearch,
                newAccount,
                deleteKeyRepeat,
                emailChange,
                accountInUse,
                guideClosing
            );
        }

        /// <summary>
        ///     One fact and not one per file. Every failure is collected so that a run reports
        ///     all broken files, not the first.
        /// </summary>
        [Fact]
        public void Every_compiled_xaml_of_the_application_loads()
        {
            var failures = Ui.Value.Failures;
            var loaded = Ui.Value.Loaded;

            Assert.True(failures.Count == 0,
                $"{failures.Count} compiled XAML file(s) do not load:{Environment.NewLine}" +
                string.Join(Environment.NewLine, failures));

            // GUARD AGAINST A TEST THAT PASSES BY DOING NOTHING. If the resource container is
            // ever named differently, or every entry ends up filtered out as "already merged",
            // everything above is a loop over an empty list - and green. Naming the window the
            // incident happened in is the cheaper half of that: renaming it should make
            // somebody look here.
            Assert.True(loaded.Count >= 8,
                $"Only {loaded.Count} component(s) were loaded - that is too few to be the "
                + $"whole application: {string.Join(", ", loaded)}");
            Assert.Contains("mainwindow.xaml", loaded);
        }

        [Fact]
        public void Delete_needs_two_clicks_in_one_opening_of_the_menu()
        {
            Assert.Null(Ui.Value.DeleteEntry);
        }

        /// <summary>
        ///     Loading a window does not build what stands in its data templates, so the list
        ///     of accounts has to be laid out with accounts in it.
        /// </summary>
        [Fact]
        public void The_account_question_is_laid_out_and_answered()
        {
            Assert.Null(Ui.Value.AccountQuestion);
        }

        [Fact]
        public void The_account_question_can_be_searched()
        {
            Assert.Null(Ui.Value.AccountSearch);
        }

        [Fact]
        public void A_new_account_takes_an_optional_email_and_password()
        {
            Assert.Null(Ui.Value.NewAccount);
        }

        [Fact]
        public void A_held_enter_does_not_confirm_the_delete()
        {
            Assert.Null(Ui.Value.DeleteKeyRepeat);
        }

        [Fact]
        public void The_account_dialog_replaces_on_a_new_email_and_refuses_a_taken_one()
        {
            Assert.Null(Ui.Value.EmailChange);
        }

        [Fact]
        public void An_account_in_a_run_cannot_be_edited_and_keeps_what_was_read()
        {
            Assert.Null(Ui.Value.AccountInUse);
        }

        [Fact]
        public void Closing_a_guide_during_the_run_cancels_it_and_closes_only_afterwards()
        {
            Assert.Null(Ui.Value.GuideClosing);
        }

        /// <summary>
        ///     The windows are never shown: <c>Window.Close</c> asks <c>Closing</c> anyway, and
        ///     without <c>Loaded</c> no real run starts.
        /// </summary>
        private static void CheckGuideClosing()
        {
            foreach (var create in new Func<Window>[] { () => new RunGuide(), () => new ReuseGuide() })
            {
                var (guide, window, closed) = Open(create);
                window.Close();
                Assert.True(guide.Cancelled);
                Assert.False(closed());
                Assert.Equal(Strings.Current["run.cancel"], guide.CloseLabel);

                // Still refused while the run has not noticed the cancel yet.
                window.Close();
                Assert.False(closed());

                guide.Run.SetCanceled();
                Pump();
                Assert.Equal(Strings.Current["run.close"], guide.CloseLabel);
                Assert.Null(guide.DialogResult);
                Assert.False(closed());
                window.Close();
                Assert.True(closed());

                // Success closes by itself, through the same Closing.
                (guide, window, closed) = Open(create);
                guide.Run.SetResult();
                Pump();
                Assert.True(guide.DialogResult);
                Assert.True(closed());
                Assert.False(guide.Cancelled);
            }

            static (GuideDouble Guide, Window Window, Func<bool> Closed) Open(Func<Window> create)
            {
                var guide = new GuideDouble();
                var window = create();
                window.DataContext = guide;
                var closed = false;
                window.Closed += (_, _) => closed = true;
                // What MvvmDialogs does for a window it has shown.
                guide.PropertyChanged += (_, change) =>
                {
                    if (change.PropertyName == nameof(guide.DialogResult)) window.Close();
                };
                guide.Start();
                return (guide, window, () => closed);
            }
        }

        /// <summary>A guide whose run ends when the test says so, without a game.</summary>
        private sealed class GuideDouble() : RunGuideBase([new RunStep("", RunStepState.Pending, "")])
        {
            public TaskCompletionSource Run { get; } = new();
            public bool Cancelled => Cancel.IsCancellationRequested;
            public override string Explain => "";
            public override string Title => "";
            protected override string LogContext => "Test";
            protected override bool AutoCloseOnSuccess => true;

            protected override Task RunAsync()
            {
                return Run.Task;
            }
        }

        private static void CheckDeleteKeyRepeat()
        {
            var delete = LogicalDescendants<Button>(new AccountCardView())
                .Single(button => BindingOperations.GetBinding(button, ButtonBase.CommandProperty)
                    ?.Path.Path == nameof(AccountCardViewModel.DeleteCommand));
            using var source = new HwndSource(new HwndSourceParameters("keys"));

            Assert.False(Press(false));
            Assert.True(Press(true));

            bool Press(bool repeated)
            {
                var press = new KeyEventArgs(
                    Keyboard.PrimaryDevice,
                    source,
                    0,
                    Key.Enter
                ) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                // WPF sets this from the keyboard message and offers no public way to.
                typeof(KeyEventArgs)
                    .GetMethod("SetRepeat", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(press, [repeated]);
                delete.RaiseEvent(press);
                return press.Handled;
            }
        }

        private static void CheckEmailChange()
        {
            var gateway = BattlenetAccountGateway.Instance;
            var before = gateway.BattlenetAccounts.ToList();
            var edited = Candidate("edited@example.com", true).LinkedTo("SMURF", "1234");
            edited.Notes = "a note";
            edited.SetRegions(Games.Wow, [BattlenetRegion.Asia]);
            edited.HotsFor(BattlenetRegion.Europe).Gold = 123;
            var active = Candidate("active@example.com");
            var archived = Candidate("archived@example.com", true);
            foreach (var account in new[] { edited, active, archived }) gateway.AddOrUpdate(account);

            try
            {
                var dialog = new AddOrEditAccountViewModel(edited);
                AssertFree(dialog, "edited@example.com");
                AssertFree(dialog, "EDITED@example.com");
                AssertTaken(dialog, "Active@example.com");
                AssertTaken(dialog, " archived@example.com ");
                dialog.OkCommand.Execute(null);
                Assert.Null(dialog.DialogResult);

                AssertFree(dialog, "changed@example.com");
                dialog.OkCommand.Execute(null);
                Assert.True(dialog.DialogResult);
                dialog.Execute(true);

                Assert.Null(gateway.FindByEmail("edited@example.com"));
                Assert.Equal(before.Count + 3, gateway.BattlenetAccounts.Count);
                var saved = gateway.FindByEmail("changed@example.com")!;
                Assert.Equal("SMURF#1234", saved.Battletag());
                Assert.Equal("demo-pass", saved.Password);
                Assert.Equal("a note", saved.Notes);
                Assert.True(saved.Inactive);
                Assert.Equal([BattlenetRegion.Europe], saved.RegionsFor(Games.Hots));
                Assert.Equal([BattlenetRegion.Asia], saved.RegionsFor(Games.Wow));
                Assert.Equal(123, saved.HotsIn(BattlenetRegion.Europe)!.Gold);

                // "+": an archived account is restored, an active one is taken.
                var added = new AddOrEditAccountViewModel(null) { HotsEurope = true };
                AssertTaken(added, "active@example.com");
                AssertFree(added, "archived@example.com");
                AssertFree(added, "new@example.com");
            }
            finally
            {
                foreach (var account in gateway.BattlenetAccounts.Except(before).ToList())
                {
                    gateway.SetArchived(account, true);
                    gateway.Remove(account);
                }
            }

            static void AssertTaken(AddOrEditAccountViewModel dialog, string email)
            {
                dialog.Email = email;
                Assert.False(dialog.SaveButtonEnabled);
                Assert.Equal(Strings.Current["dialog.emailTaken"], dialog.SaveHint);
            }

            static void AssertFree(AddOrEditAccountViewModel dialog, string email)
            {
                dialog.Email = email;
                Assert.True(dialog.SaveButtonEnabled);
                Assert.Equal("", dialog.SaveHint);
            }
        }

        private static void CheckAccountInUse()
        {
            var gateway = BattlenetAccountGateway.Instance;
            var before = gateway.BattlenetAccounts.ToList();
            var running = Candidate("running@example.com");
            running.SetRegions(Games.Hots, [BattlenetRegion.Europe, BattlenetRegion.Americas]);
            var old = running.HotsFor(BattlenetRegion.Europe);
            old.Tier = HotsRankTier.Silver;
            old.Division = 3;
            old.PenaltyGames = 2;
            old.Heroes = ["muradin", "lucio"];
            var other = Candidate("other@example.com");
            var archived = Candidate("archived@example.com", true);
            foreach (var account in new[] { running, other, archived }) gateway.AddOrUpdate(account);

            try
            {
                var dialog = new AddOrEditAccountViewModel(running);
                var otherDialog = new AddOrEditAccountViewModel(other);
                Assert.True(RunningGame.Instance.TryBegin(running));
                Assert.False(RunningGame.Instance.TryBegin(other));

                // A copy: the e-mail decides, not the object.
                Assert.True(Blocked(running.Copy(), BattlenetRegion.Europe));
                Assert.True(Blocked(running.Copy(), BattlenetRegion.Americas));
                Assert.False(Blocked(other, BattlenetRegion.Europe));
                Assert.True(otherDialog.SaveButtonEnabled);

                dialog.Password = "typed-pass";
                dialog.Notes = "typed note";
                dialog.Email = "changed@example.com";
                dialog.HotsPenaltyGames = 5;
                dialog.OkCommand.Execute(null);
                Assert.Null(dialog.DialogResult);
                Assert.False(dialog.SaveButtonEnabled);
                Assert.Equal(Strings.Current["dialog.accountInUse"], dialog.SaveHint);

                // What a run does: it writes into the account of the list and saves it.
                running.Name = "SMURF";
                running.Discriminator = "1234";
                old.Tier = HotsRankTier.Gold;
                old.Division = 1;
                old.PenaltyGames = 1;
                old.Heroes = ["muradin", "lucio", "ana"];
                old.Gold = 123;
                running.HotsFor(BattlenetRegion.Americas).Gold = 456;
                gateway.UpdateInteraction(running);
                RunningGame.Instance.End();

                Assert.False(Blocked(running, BattlenetRegion.Europe));
                Assert.True(dialog.SaveButtonEnabled);
                Assert.Equal("", dialog.SaveHint);
                dialog.OkCommand.Execute(null);
                Assert.True(dialog.DialogResult);
                dialog.Execute(true);

                Assert.Null(gateway.FindByEmail("running@example.com"));
                var saved = gateway.FindByEmail("changed@example.com")!;
                Assert.Equal("typed-pass", saved.Password);
                Assert.Equal("typed note", saved.Notes);
                Assert.Equal("SMURF#1234", saved.Battletag());
                var read = saved.HotsIn(BattlenetRegion.Europe)!;
                Assert.Equal(HotsRankTier.Gold, read.Tier);
                Assert.Equal(1, read.Division);
                Assert.Equal(["muradin", "lucio", "ana"], read.Heroes);
                Assert.Equal(123, read.Gold);
                Assert.Equal(456, saved.HotsIn(BattlenetRegion.Americas)!.Gold);
                // Typed by hand, so it wins over the value that was read.
                Assert.Equal(5, read.PenaltyGames);

                // "+" on the e-mail of an archived account would write into that account.
                var added = new AddOrEditAccountViewModel(null)
                {
                    HotsEurope = true,
                    Email = "archived@example.com"
                };
                Assert.True(RunningGame.Instance.TryBegin(archived));
                added.OkCommand.Execute(null);
                Assert.Null(added.DialogResult);
                Assert.Equal(Strings.Current["dialog.accountInUse"], added.SaveHint);
                RunningGame.Instance.End();
                added.OkCommand.Execute(null);
                Assert.True(added.DialogResult);
            }
            finally
            {
                RunningGame.Instance.End();
                foreach (var account in gateway.BattlenetAccounts.Except(before).ToList())
                {
                    gateway.SetArchived(account, true);
                    gateway.Remove(account);
                }
            }

            static bool Blocked(BattlenetAccount account, BattlenetRegion region)
            {
                return new AccountCardViewModel(new AccountRegion(account, region)).EditBlocked;
            }
        }

        private static void CheckDeleteEntry()
        {
            var gateway = BattlenetAccountGateway.Instance;
            var active = Candidate("active@example.com");
            var archived = Candidate("archived@example.com", true);
            gateway.AddOrUpdate(active);
            gateway.AddOrUpdate(archived);

            Assert.Equal(Visibility.Collapsed,
                new AccountCardViewModel(new AccountRegion(active, BattlenetRegion.Europe)).DeleteVisibility);

            var row = new AccountRegion(archived, BattlenetRegion.Europe);
            var card = new AccountCardViewModel(row) { ActionsMenuOpen = true };
            Assert.Equal(Visibility.Visible, card.DeleteVisibility);
            var unarmed = card.DeleteLabel;

            card.DeleteCommand.Execute(null);
            Assert.NotEqual(unarmed, card.DeleteLabel);
            Assert.True(card.ActionsMenuOpen);

            card.ActionsMenuOpen = false;
            Assert.Equal(unarmed, card.DeleteLabel);

            card.ActionsMenuOpen = true;
            card.DeleteCommand.Execute(null);
            card.Row = row;
            Assert.Equal(unarmed, card.DeleteLabel);

            card.DeleteCommand.Execute(null);
            Assert.Contains(archived, gateway.BattlenetAccounts);

            card.DeleteCommand.Execute(null);
            Assert.False(card.ActionsMenuOpen);
            Assert.DoesNotContain(archived, gateway.BattlenetAccounts);
            Assert.Contains(active, gateway.BattlenetAccounts);

            // No row may be left: the next check lays the loaded views out, and a row's images
            // resolve against the entry assembly, which here is the test host.
            gateway.SetArchived(active, true);
            gateway.Remove(active);
        }

        private static void CheckAccountQuestion()
        {
            // App.OnStartup is still queued and applies the stored language. Let it happen
            // before a language is chosen here.
            Pump();
            var untagged = Candidate("untagged@example.com");
            var tagged = Candidate("tagged@example.com").LinkedTo("OLDNAME", "1234");
            var archived = Candidate("archived@example.com", true);
            var filler = Enumerable.Range(0, 30)
                .Select(i => Candidate($"filler{i}@example.com"));
            IReadOnlyList<BattlenetAccount> candidates = [untagged, tagged, archived, .. filler];

            // The longest wording decides whether the window still fits, so all four are tried.
            foreach (var language in Enum.GetValues<AppLanguage>())
            {
                Strings.Use(language);
                try
                {
                    var guide = new RunGuideViewModel();
                    var window = new RunGuide { DataContext = guide };
                    var content = (FrameworkElement)window.Content;

                    var answer = guide.AskAccount("NEWNAME#5678", candidates);
                    Layout(content);

                    var list = (ScrollViewer)window.FindName("AccountList");
                    Assert.True(list.ScrollableHeight > 0, "The account list does not scroll.");
                    Assert.Equal(candidates.Count, Descendants<Button>(list).Count());
                    // 752 for the window, and its border takes a point above and below.
                    Assert.True(content.DesiredSize.Height <= 750,
                        $"{language}: the guide is {content.DesiredSize.Height:0} points high.");
                    Assert.Contains(Strings.Current["account.archived"], guide.AccountChoices[2].Detail);

                    // Already carries a battletag: notice first, and back leads to the list.
                    guide.AccountChoices[1].Command.Execute(null);
                    Layout(content);
                    Assert.Equal(Visibility.Visible, guide.RenameVisibility);
                    Assert.Equal(Visibility.Collapsed, guide.AccountVisibility);
                    Assert.Contains("OLDNAME#1234", guide.RenameNotice);
                    Assert.Contains("NEWNAME#5678", guide.RenameNotice);

                    guide.RenameBackCommand.Execute(null);
                    Layout(content);
                    Assert.Equal(Visibility.Visible, guide.AccountVisibility);
                    Assert.False(answer.IsCompleted);

                    guide.AccountChoices[1].Command.Execute(null);
                    Layout(content);
                    guide.RenameConfirmCommand.Execute(null);
                    Layout(content);
                    Assert.True(answer.IsCompletedSuccessfully);
                    Assert.Same(tagged, answer.Result!.Account);
                    Assert.Equal("OLDNAME#1234", tagged.Battletag());

                    // No battletag yet: no notice.
                    answer = guide.AskAccount("NEWNAME#5678", candidates);
                    guide.AccountChoices[0].Command.Execute(null);
                    Layout(content);
                    Assert.Same(untagged, answer.Result!.Account);

                    answer = guide.AskAccount("NEWNAME#5678", candidates);
                    guide.CreateNewCommand.Execute(null);
                    Layout(content);
                    Assert.False(answer.IsCompleted);
                    guide.NewAccountConfirmCommand.Execute(null);
                    Layout(content);
                    Assert.True(answer.Result!.IsNew);

                    // Cancel, out of the notice as well.
                    answer = guide.AskAccount("NEWNAME#5678", candidates);
                    guide.AccountChoices[1].Command.Execute(null);
                    Layout(content);
                    guide.CloseCommand.Execute(null);
                    Layout(content);
                    Assert.True(answer.IsCompletedSuccessfully);
                    Assert.Null(answer.Result);
                }
                finally
                {
                    Strings.Use(AppLanguage.English);
                }
            }
        }

        private static void CheckAccountSearch()
        {
            var ghost = Candidate("zulu@example.com").LinkedTo("GHOSTLANE", "4092");
            var other = Candidate("alpha@example.com").LinkedTo("GHOSTRIDER", "1111");
            var untagged = Candidate("middle@example.org");
            var filler = Enumerable.Range(0, 30)
                .Select(i => Candidate($"filler{i}@example.net"));
            IReadOnlyList<BattlenetAccount> candidates = [untagged, ghost, other, .. filler];

            var guide = new RunGuideViewModel();
            var window = new RunGuide { DataContext = guide };
            var content = (FrameworkElement)window.Content;
            var box = (TextBox)window.FindName("AccountSearchBox");
            var list = (ScrollViewer)window.FindName("AccountList");

            var answer = guide.AskAccount("NEWNAME#5678", candidates);
            Layout(content);
            var height = content.DesiredSize.Height;
            Assert.Equal(Visibility.Collapsed, guide.NoAccountVisibility);

            AssertFound("ghost 40", ghost);
            AssertFound("MIDDLE@", untagged);
            AssertFound("ghost", ghost, other);
            AssertFound("ghost 9999");
            Assert.Equal(Visibility.Visible, guide.NoAccountVisibility);
            var create = Descendants<Button>(content)
                .Single(button => button.Command == guide.CreateNewCommand);
            Assert.Equal(Visibility.Visible, create.Visibility);
            Assert.True(create.ActualHeight > 0);
            AssertFound("", [.. candidates]);

            // The notice and back: the search is still there.
            AssertFound("ghost 40", ghost);
            guide.AccountChoices[0].Command.Execute(null);
            Layout(content);
            Assert.Equal(Visibility.Visible, guide.RenameVisibility);
            guide.RenameBackCommand.Execute(null);
            AssertFound("ghost 40", ghost);

            // The form for a new account and back: still there as well.
            guide.CreateNewCommand.Execute(null);
            Layout(content);
            Assert.Equal(Visibility.Collapsed, guide.AccountVisibility);
            Assert.Equal(Visibility.Visible, guide.NewAccountBackVisibility);
            guide.NewAccountBackCommand.Execute(null);
            Layout(content);
            Assert.Equal(Visibility.Visible, guide.AccountVisibility);
            Assert.Equal("ghost 40", box.Text);
            AssertFound("ghost 40", ghost);
            Assert.False(answer.IsCompleted);

            guide.CreateNewCommand.Execute(null);
            Layout(content);
            guide.NewAccountConfirmCommand.Execute(null);
            Layout(content);
            Assert.True(answer.IsCompletedSuccessfully);

            // A new question starts with an empty box.
            _ = guide.AskAccount("NEWNAME#5678", candidates);
            Layout(content);
            Assert.Equal("", box.Text);
            Assert.Equal(candidates.Count, guide.AccountChoices.Count);

            // A list below its maximum keeps its smaller height as well.
            guide = new RunGuideViewModel();
            window = new RunGuide { DataContext = guide };
            content = (FrameworkElement)window.Content;
            box = (TextBox)window.FindName("AccountSearchBox");
            list = (ScrollViewer)window.FindName("AccountList");
            _ = guide.AskAccount("NEWNAME#5678", [ghost]);
            Layout(content);
            Assert.True(content.DesiredSize.Height < height);
            height = content.DesiredSize.Height;
            AssertFound("nobody");

            void AssertFound(string search, params BattlenetAccount[] expected)
            {
                box.Text = search;
                Layout(content);
                Assert.Equal(
                    expected.Select(account => account.DisplayName),
                    guide.AccountChoices.Select(choice => choice.Label)
                );
                Assert.Equal(expected.Length, Descendants<Button>(list).Count());
                Assert.Equal(height, content.DesiredSize.Height);
            }
        }

        private static void CheckNewAccount()
        {
            var gateway = BattlenetAccountGateway.Instance;
            var before = gateway.BattlenetAccounts.Count;
            var active = Candidate("a.rather.long.active.address@example.com");
            var archived = Candidate("archived@example.com", true);
            var placeholder = Candidate(BattlenetAccount.PlaceholderEmail("TAKEN", "5678"), true);
            foreach (var stored in new[] { active, archived, placeholder })
            {
                // Without a region there is no row, whose images would not resolve in the test host.
                stored.SetRegions(Games.Hots, []);
                gateway.AddOrUpdate(stored);
            }

            try
            {
                foreach (var language in Enum.GetValues<AppLanguage>())
                {
                    Strings.Use(language);
                    var guide = new RunGuideViewModel();
                    var window = new RunGuide { DataContext = guide };
                    var content = (FrameworkElement)window.Content;
                    var email = (TextBox)window.FindName("NewEmailBox");
                    var password = (PasswordBox)window.FindName("NewPasswordBox");

                    // An empty list: the form at once, without a way back.
                    var answer = guide.AskAccount("LONGESTBATTLETAG#567890", []);
                    Layout(content);
                    Assert.Equal(Visibility.Visible, guide.NewAccountVisibility);
                    Assert.Equal(Visibility.Collapsed, guide.AccountVisibility);
                    Assert.Equal(Visibility.Collapsed, guide.NewAccountBackVisibility);
                    guide.NewAccountConfirmCommand.Execute(null);
                    Layout(content);
                    Assert.True(answer.Result!.Account!.HasPlaceholderEmail);
                    Assert.Equal("", answer.Result.Account.Password);

                    // Taken addresses keep the form and what was typed.
                    answer = guide.AskAccount("LONGESTBATTLETAG#567890", [active]);
                    guide.CreateNewCommand.Execute(null);
                    Layout(content);
                    password.Password = "typed-pass";
                    foreach (var taken in new[] { archived.Email, $" {active.Email.ToUpperInvariant()} " })
                    {
                        email.Text = taken;
                        guide.NewAccountConfirmCommand.Execute(null);
                        Layout(content);
                        Assert.False(answer.IsCompleted);
                        Assert.Equal(Visibility.Visible, guide.NewAccountVisibility);
                        Assert.Equal(Visibility.Visible, guide.NewAccountProblemVisibility);
                        Assert.Contains(taken.Trim().ToLowerInvariant(), guide.NewAccountProblem);
                        Assert.DoesNotContain("typed-pass", guide.NewAccountProblem);
                        Assert.Equal("typed-pass", password.Password);
                    }

                    // With the message, because that is the form at its highest.
                    Assert.True(content.DesiredSize.Height <= 750,
                        $"{language}: the form is {content.DesiredSize.Height:0} points high.");

                    email.Text = "  New@Example.com ";
                    guide.NewAccountConfirmCommand.Execute(null);
                    Layout(content);
                    Assert.True(answer.Result!.IsNew);
                    Assert.Equal("new@example.com", answer.Result.Account!.Email);
                    Assert.Equal("typed-pass", answer.Result.Account.Password);
                    AssertPasswordGone();

                    // Back forgets the password, and so does cancelling.
                    answer = guide.AskAccount("TAKEN#5678", [active]);
                    guide.CreateNewCommand.Execute(null);
                    Layout(content);
                    Assert.Equal("", email.Text);
                    Assert.Equal(Visibility.Collapsed, guide.NewAccountProblemVisibility);
                    password.Password = "typed-pass";
                    guide.NewAccountBackCommand.Execute(null);
                    Layout(content);
                    Assert.Equal(Visibility.Visible, guide.AccountVisibility);
                    AssertPasswordGone();

                    // The placeholder address can be taken as well.
                    guide.CreateNewCommand.Execute(null);
                    Layout(content);
                    guide.NewAccountConfirmCommand.Execute(null);
                    Layout(content);
                    Assert.False(answer.IsCompleted);
                    Assert.Contains(placeholder.Email, guide.NewAccountProblem);

                    password.Password = "typed-pass";
                    guide.CloseCommand.Execute(null);
                    Layout(content);
                    Assert.True(answer.IsCompletedSuccessfully);
                    Assert.Null(answer.Result);
                    AssertPasswordGone();
                    Assert.Equal(before + 3, gateway.BattlenetAccounts.Count);

                    void AssertPasswordGone()
                    {
                        Assert.Equal("", guide.NewPassword);
                        Assert.Equal("", password.Password);
                    }
                }
            }
            finally
            {
                Strings.Use(AppLanguage.English);
                gateway.SetArchived(active, true);
                gateway.Remove(active);
                gateway.Remove(archived);
                gateway.Remove(placeholder);
            }
        }

        /// <summary>Background, because <see cref="Sta" /> shuts down at a lower priority.</summary>
        private static void Pump()
        {
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
        }

        /// <summary>
        ///     Lets queued continuations and bindings run, then measures at the window's width.
        /// </summary>
        private static void Layout(FrameworkElement content)
        {
            Pump();
            content.Measure(new Size(518, double.PositiveInfinity));
            content.Arrange(new Rect(content.DesiredSize));
            content.UpdateLayout();
        }

        private static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T hit) yield return hit;
                foreach (var below in Descendants<T>(child)) yield return below;
            }
        }

        private static IEnumerable<T> LogicalDescendants<T>(DependencyObject parent) where T : DependencyObject
        {
            foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
            {
                if (child is T hit) yield return hit;
                foreach (var below in LogicalDescendants<T>(child)) yield return below;
            }
        }

        private static BattlenetAccount Candidate(string email, bool archived = false)
        {
            var account = new BattlenetAccount
            {
                Name = "",
                Discriminator = "",
                Email = email,
                Password = "demo-pass",
                Notes = "",
                LatestInteractionAt = new DateTime(2026, 8, 21, 19, 40, 0),
                Inactive = archived
            };
            account.SetRegions(Games.Hots, [BattlenetRegion.Europe]);
            return account;
        }

        /// <summary>
        ///     Every XAML the application ships, as the lower-case component path the build
        ///     gave it - <c>ui/mvvm/view/errorbox.xaml</c>. Read out of the resource container
        ///     rather than off the file system: what is not in there does not ship, and what
        ///     is on disk but excluded from the project would be tested for nothing.
        /// </summary>
        private static IEnumerable<string> ComponentPaths()
        {
            var assembly = typeof(App).Assembly;
            using var stream = assembly.GetManifestResourceStream("Battledeck.g.resources")
                               ?? throw new InvalidOperationException(
                                   "Battledeck.g.resources is missing - the app assembly carries no compiled XAML at all.");

            using var reader = new ResourceReader(stream);
            var found = new List<string>();

            foreach (DictionaryEntry entry in reader)
            {
                var name = (string)entry.Key;
                if (name.EndsWith(".baml", StringComparison.OrdinalIgnoreCase))
                {
                    found.Add(name[..^".baml".Length] + ".xaml");
                }
            }

            Assert.True(found.Count > 0, "No .baml entries in Battledeck.g.resources.");
            return found;
        }

        /// <summary>
        ///     The dictionaries app.xaml merged, in the same lower-case component form as
        ///     <see cref="ComponentPaths" />. Taken from the loaded application and not from a
        ///     list in this file, so that a dictionary added to app.xaml is covered without
        ///     anybody editing the test.
        /// </summary>
        private static HashSet<string> MergedSources()
        {
            var sources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var dictionary in Application.Current.Resources.MergedDictionaries)
            {
                if (dictionary.Source is not { } source) continue;

                // Two forms appear here: "UI/Theme/X.xaml" relative to the application, and
                // the absolute pack URI of the ToastNotifications theme. Only the tail is
                // comparable, and a foreign assembly's file never matches one of ours anyway.
                var path = source.OriginalString;
                var marker = path.IndexOf(";component/", StringComparison.OrdinalIgnoreCase);
                if (marker >= 0) path = path[(marker + ";component/".Length)..];

                sources.Add(path.TrimStart('/').ToLowerInvariant());
            }

            return sources;
        }
    }
}

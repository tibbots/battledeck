using CommunityToolkit.Mvvm.Input;
using Serilog;
using Battledeck.Backend.Automation;
using Battledeck.Backend.Entity;
using Battledeck.Backend.Gateway;
using Battledeck.Backend.Texts;
using System.Windows;
using System.Windows.Input;

namespace Battledeck.UI.MVVM.View
{
    /// <summary>
    ///     One offered region: the word, the two letters, and the pick.
    ///     <para>
    ///         The command sits in the record and is not looked up via <c>RelativeSource</c> -
    ///         the same construction as the start menu of an account row, and for the same
    ///         reason: a field in the record cannot bind into nothing.
    ///     </para>
    /// </summary>
    public sealed record RegionChoice(string Label, string ShortName, BattlenetRegion Region, ICommand Command);

    /// <summary>One account an unknown battletag can be linked to, with the pick in it.</summary>
    public sealed record AccountChoice(
        string Label,
        string Detail,
        ICommand Command
    );

    /// <summary>
    ///     The answer to "whose battletag is this": an account of the list, or a new one -
    ///     <c>null</c> until the form for it is filled in. A type of its own because no answer
    ///     at all - cancelled - is a third case.
    /// </summary>
    public sealed record AccountAnswer(BattlenetAccount? Account, bool IsNew = false);

    /// <summary>
    ///     The window that walks a human through refreshing from a client that is already
    ///     running - and that exists because of one measured fact: <b>the client has to hold the
    ///     foreground, and only the human can put it there</b>. The frame it runs in -
    ///     <see cref="Steps" />, <see cref="CloseCommand" />, <see cref="Start" />, the step
    ///     bookkeeping - is <see cref="RunGuideBase" />; this class is what is specific to
    ///     refreshing from an account that is not yet known.
    ///     <para>
    ///         <b>Why the app cannot do it itself.</b> Measured over three evenings ending
    ///         23.08.2026: a Heroes of the Storm client in exclusive full screen that loses the
    ///         front keeps rendering through an invisible <c>D3DProxyWindow</c> at full size
    ///         while its INPUT window shrinks to a 160x28 placeholder. Captures still work -
    ///         they only need a rectangle off the screen - but every click at picture
    ///         coordinates goes to where that point sits on the DESKTOP, which is this
    ///         application, which takes the front, which collapses the client again.
    ///         <c>SetForegroundWindow</c> from outside restores the window without restoring the
    ///         display; three methods were tried and all three failed. What worked, first time,
    ///         was a human pressing Alt+Tab.
    ///     </para>
    ///     <para>
    ///         <b>So the wait is the feature, and it waits on the measurement rather than on a
    ///         clock.</b> <c>GameWindow.IsForemostAndPlayable</c> answers "clicks will land"; the
    ///         guide asks it three times a second. An earlier version simply slept six seconds,
    ///         which was a race with the human on one side and no way to tell whether it had been
    ///         won.
    ///     </para>
    ///     <para>
    ///         <b>It shows the progress it already had.</b> The run reports its steps as a
    ///         <see cref="ProgressStep" /> - a key and its arguments, not a finished string -
    ///         because this window is no longer the only reader: <c>smurftown.log</c> still
    ///         wants the same step in English, via <c>Strings.ForLog</c>, while this window
    ///         renders it through <c>Strings.Format</c>. Until 24.08.2026 there was no reader
    ///         here, so the step rendered once, in English, straight into the log.
    ///     </para>
    ///     <para>
    ///         <b>The region question is a step and not a second dialog.</b> It used to open
    ///         a window of its own in the middle of the run, which meant a second window taking
    ///         the front at the worst possible moment. Now it is asked here, and the step after
    ///         it waits for the client to come back - because answering means alt-tabbing away
    ///         from the game. That window is gone; what survived of it is
    ///         <see cref="RegionChoice" /> above. The account question - which account an unknown
    ///         battletag belongs to - is asked in the same way and for the same reason.
    ///     </para>
    ///     <para>
    ///         <b>The run works on a copy of the account</b> and saves it once the values are
    ///         read. The account objects are shared with the list, so a run cancelled before
    ///         that point leaves neither the list nor <c>data.yaml</c> changed.
    ///     </para>
    ///     <para>
    ///         <b>Nothing closes itself.</b> The guide sits behind a full-screen client for the
    ///         whole run; whoever comes back wants to read what happened, not to find an empty
    ///         screen where a window used to be. That is <see cref="AutoCloseOnSuccess" />
    ///         answering <c>false</c> - <see cref="ReuseGuideViewModel" /> is the funnel that
    ///         answers it the other way.
    ///     </para>
    /// </summary>
    public sealed class RunGuideViewModel : RunGuideBase
    {
        private const int StepFront = 0;
        private const int StepAccount = 1;
        private const int StepRegion = 2;
        private const int StepRead = 3;
        private const int StepDone = 4;

        private static readonly BattlenetAccountGateway _gateway = BattlenetAccountGateway.Instance;

        /// <summary>
        ///     Whether the loot chests are emptied before the reading. Picked in the menu under
        ///     the header chip and carried through unchanged - see
        ///     <see cref="ViewModel.RunningGame.RefreshWithChestsCommand" />.
        ///     <para>
        ///         <b>No step of its own in the funnel</b>, and that is a decision rather than an
        ///         omission: the opening reports through the same <c>IProgress&lt;string&gt;</c>
        ///         as everything else, so it writes into the detail line of "read the values" -
        ///         chest by chest, with the counter it stops on. A sixth step would stand there
        ///         greyed out on every run that opens nothing.
        ///     </para>
        /// </summary>
        private readonly bool _openChests;

        private string _regionQuestion = "";
        private Visibility _regionVisibility = Visibility.Collapsed;
        private IReadOnlyList<RegionChoice> _regionChoices = [];
        private TaskCompletionSource<BattlenetRegion?>? _regionAnswer;

        private string _accountQuestion = "";
        private Visibility _accountVisibility = Visibility.Collapsed;
        private IReadOnlyList<BattlenetAccount> _accountCandidates = [];
        private IReadOnlyList<AccountChoice> _accountChoices = [];
        private string _accountSearch = "";
        private TaskCompletionSource<AccountAnswer?>? _accountAnswer;
        private RelayCommand? _createNewCommand;

        private string _renameNotice = "";
        private Visibility _renameVisibility = Visibility.Collapsed;
        private TaskCompletionSource<bool?>? _renameAnswer;
        private RelayCommand? _renameConfirmCommand;
        private RelayCommand? _renameBackCommand;

        private string _newBattletag = "";
        private string _newAccountHint = "";
        private string _newEmail = "";
        private string _newPassword = "";
        private string _newAccountProblem = "";
        private Visibility _newAccountVisibility = Visibility.Collapsed;
        private Visibility _newAccountBackVisibility = Visibility.Collapsed;
        private TaskCompletionSource<BattlenetAccount?>? _newAccountAnswer;
        private RelayCommand? _newAccountConfirmCommand;
        private RelayCommand? _newAccountBackCommand;

        public RunGuideViewModel(bool openChests = false) : base(
        [
            new RunStep(Strings.Current["run.stepFront"], RunStepState.Pending, ""),
            new RunStep(Strings.Current["run.stepAccount"], RunStepState.Pending, ""),
            new RunStep(Strings.Current["run.stepRegion"], RunStepState.Pending, ""),
            new RunStep(Strings.Current["run.stepRead"], RunStepState.Pending, ""),
            new RunStep(Strings.Current["run.stepDone"], RunStepState.Pending, "")
        ])
        {
            _openChests = openChests;
        }

        public override string Explain => Strings.Current["run.explain"];
        public override string Title => Strings.Current["run.title"];
        protected override string LogContext => "Refreshing from the running client";

        /// <summary>See the type doc - the guide never closes on its own, success or not.</summary>
        protected override bool AutoCloseOnSuccess => false;

        public string RegionQuestion
        {
            get => _regionQuestion;
            private set => SetProperty(ref _regionQuestion, value);
        }

        public Visibility RegionVisibility
        {
            get => _regionVisibility;
            private set => SetProperty(ref _regionVisibility, value);
        }

        public IReadOnlyList<RegionChoice> RegionChoices
        {
            get => _regionChoices;
            private set => SetProperty(ref _regionChoices, value);
        }

        public string AccountQuestion
        {
            get => _accountQuestion;
            private set => SetProperty(ref _accountQuestion, value);
        }

        public Visibility AccountVisibility
        {
            get => _accountVisibility;
            private set => SetProperty(ref _accountVisibility, value);
        }

        public IReadOnlyList<AccountChoice> AccountChoices
        {
            get => _accountChoices;
            private set
            {
                if (SetProperty(ref _accountChoices, value)) OnPropertyChanged(nameof(NoAccountVisibility));
            }
        }

        /// <summary>Narrows <see cref="AccountChoices" /> by the rule of the main list.</summary>
        public string AccountSearch
        {
            get => _accountSearch;
            set
            {
                if (SetProperty(ref _accountSearch, value ?? "")) ShowMatchingAccounts();
            }
        }

        public Visibility NoAccountVisibility =>
            _accountChoices.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        public ICommand CreateNewCommand => _createNewCommand ??=
            new RelayCommand(() => _accountAnswer?.TrySetResult(new AccountAnswer(null, true)));

        /// <summary>What linking does to an account that already carries a battletag.</summary>
        public string RenameNotice
        {
            get => _renameNotice;
            private set => SetProperty(ref _renameNotice, value);
        }

        public Visibility RenameVisibility
        {
            get => _renameVisibility;
            private set => SetProperty(ref _renameVisibility, value);
        }

        public ICommand RenameConfirmCommand =>
            _renameConfirmCommand ??= new RelayCommand(() => _renameAnswer?.TrySetResult(true));

        public ICommand RenameBackCommand =>
            _renameBackCommand ??= new RelayCommand(() => _renameAnswer?.TrySetResult(false));

        public string NewAccountHint
        {
            get => _newAccountHint;
            private set => SetProperty(ref _newAccountHint, value);
        }

        public string NewEmail
        {
            get => _newEmail;
            set => SetProperty(ref _newEmail, value ?? "");
        }

        /// <summary>Emptied as soon as the form is answered - see <see cref="AskNewAccount" />.</summary>
        public string NewPassword
        {
            get => _newPassword;
            set => SetProperty(ref _newPassword, value ?? "");
        }

        public string NewAccountProblem
        {
            get => _newAccountProblem;
            private set
            {
                if (SetProperty(ref _newAccountProblem, value))
                    OnPropertyChanged(nameof(NewAccountProblemVisibility));
            }
        }

        public Visibility NewAccountProblemVisibility =>
            _newAccountProblem.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        public Visibility NewAccountVisibility
        {
            get => _newAccountVisibility;
            private set => SetProperty(ref _newAccountVisibility, value);
        }

        /// <summary>Collapsed when the account list is empty: there is no list to go back to.</summary>
        public Visibility NewAccountBackVisibility
        {
            get => _newAccountBackVisibility;
            private set => SetProperty(ref _newAccountBackVisibility, value);
        }

        public ICommand NewAccountConfirmCommand =>
            _newAccountConfirmCommand ??= new RelayCommand(CreateAccount);

        public ICommand NewAccountBackCommand =>
            _newAccountBackCommand ??= new RelayCommand(() => _newAccountAnswer?.TrySetResult(null));

        protected override async Task RunAsync()
        {
            // The progress channel of the run, finally pointed at something that is not only
            // the log. It writes into whichever step is active, so the detail line follows the
            // funnel without the backend knowing there is one.
            //
            // EACH STEP CARRIES A KEY, NOT A FINISHED STRING - see ProgressStep. The log wants
            // it in English regardless of the UI language, this window wants it in the human's
            // language; a string, once rendered, cannot answer both.
            var progress = new Progress<ProgressStep>(step =>
            {
                Log.Information("Running client: {Step}", Strings.FormatForLog(step.Key, step.Args));
                Detail(Current, Strings.Format(step.Key, step.Args));
            });

            if (!await WaitForClient(StepFront, "run.bringToFront")) return;
            Done(StepFront, "");

            // ------------------------------------------------------------------ the account
            Begin(StepAccount);
            var changes = new List<string>();
            var session = await Task.Run(() => GameSession.AttachToRunning(progress), Cancel.Token);

            // expected: null - nobody said who should be standing there. This reading IS the
            // identification, and the values come along in the same capture; see
            // ProfileReader.ReadAsync.
            var reading = await Task.Run(() => ProfileReader.ReadAsync(session, null, Cancel.Token),
                Cancel.Token);
            Log.Information("Running client: {Note}", reading.Note);

            var seen = reading.SeenBattletag;
            if (!BattlenetAccount.TrySplitBattletag(seen, out var name, out var discriminator))
            {
                Fail(StepAccount, Strings.Format("problem.runNotATag", seen ?? ""));
                return;
            }

            // A copy from here on, saved after the reading - see the type doc.
            var account = _gateway.FindByBattletag(seen)?.Copy();
            if (account == null)
            {
                // FindByBattletag answers "zero" and "more than one" the same way - null.
                // Only the first may go on; another account on top of an already
                // ambiguous battletag would add a third guess to two, not resolve either.
                if (_gateway.IsAmbiguousBattletag(seen))
                {
                    Fail(StepAccount, Strings.Format("problem.runAmbiguousTag", seen!));
                    return;
                }

                var candidates = _gateway.LinkCandidates();
                if (candidates.Count > 0)
                {
                    // Before the question and not after it: answering takes the client out of
                    // the front, and a misread tag must not become an account's name.
                    Detail(StepAccount, Strings.Format("run.tagCheck", seen));
                    var second = await Task.Run(
                        () => ProfileReader.ReadAsync(
                            session,
                            null,
                            Cancel.Token
                        ),
                        Cancel.Token);
                    Log.Information("Running client, second capture: {Note}", second.Note);

                    if (!seen!.Equals(second.SeenBattletag, StringComparison.OrdinalIgnoreCase))
                    {
                        Fail(StepAccount, Strings.Format(
                            "problem.runTagUnconfirmed",
                            seen,
                            second.SeenBattletag ?? ""
                        ));
                        return;
                    }

                    reading = second;
                }

                var answer = await AskAccount(seen!, candidates);
                if (answer == null)
                {
                    Log.Information("{Battletag}: account question cancelled - nothing written", seen);
                    Fail(StepAccount, Strings.Current["run.cancelled"]);
                    return;
                }

                if (answer.IsNew)
                {
                    account = answer.Account!;
                    changes.Add(Strings.Format("change.accountCreated", account.Battletag()));
                    Log.Information(
                        "New account created from the running client: {Battletag} / {Email}",
                        account.Battletag(),
                        account.Email
                    );
                }
                else
                {
                    account = LinkAccount(
                        answer.Account!,
                        name!,
                        discriminator!,
                        changes
                    );
                }
            }

            Done(StepAccount, account.Battletag());

            // ------------------------------------------------------------------- the region
            Begin(StepRegion);
            var region = await ResolveRegion(account, changes);
            if (region == null)
            {
                Log.Information("{Battletag}: region question cancelled - nothing written",
                    account.Battletag());
                Fail(StepRegion, Strings.Current["run.cancelled"]);
                return;
            }

            Done(StepRegion, region.Value.DisplayName());

            // -------------------------------------------------------------------- the values
            Begin(StepRead);

            // ANSWERING MEANT COMING HERE, so the client is behind us again. Without this
            // second wait the first click of the reading would go to the desktop - which is
            // exactly the failure this whole window exists to prevent. For an account with one
            // region nothing was asked and this returns at once.
            if (!await WaitForClient(StepRead, "run.backToFront")) return;

            // HotsFor and not HotsIn: this is a write, so the record has to come into being if
            // it does not exist yet.
            var data = account.HotsFor(region.Value);
            var problems = new List<string>();

            // Matches = true: the identity is settled - it is what found this account in the
            // first place. ApplyProfile refuses anything else, and that refusal is the last
            // floor before data.yaml.
            await Task.Run(() => HotsReadout.ReadAll(session, account, data,
                reading with { Matches = true }, _openChests, progress, changes, problems),
                Cancel.Token);

            // The reading itself does not stop on Cancel. Up to here only the copy has changed,
            // so leaving now keeps the promise that a cancelled run writes nothing.
            Cancel.Token.ThrowIfCancellationRequested();

            data.ReadAt = DateTime.Now;

            // Saves the file and rebuilds the rows in one go, so the row picks the new values
            // up. That the account was read counts as an interaction with it - the list sorts
            // by that.
            _gateway.UpdateInteraction(account);

            Done(StepRead, changes.Count == 0
                ? Strings.Format("toast.nothingChanged", account.Battletag())
                : string.Join(", ", changes));

            // ---------------------------------------------------------------- the done marker
            Begin(StepDone);

            // Same as with "Play and refresh data": the client would otherwise stand on some
            // collection screen, and whoever looks over cannot tell whether the app has
            // finished or is still paging. On ARAM it has finished - and the human can hit
            // "Ready" right away.
            await Task.Run(() => PlayScreen.ShowAramAsync(session), Cancel.Token);

            Done(StepDone, problems.Count == 0 ? "" : string.Join(" · ", problems));
        }

        /// <summary>
        ///     Asks which account an unknown battletag belongs to, offering
        ///     <paramref name="candidates" /> in their order plus a new one. An account that
        ///     already carries a battletag is confirmed first, and a new one gets its form, both
        ///     with a way back to the list. Without candidates the form comes at once.
        ///     <c>null</c> means cancelled. Internal for the test that lays the question out.
        /// </summary>
        internal async Task<AccountAnswer?> AskAccount(string battletag,
            IReadOnlyList<BattlenetAccount> candidates)
        {
            AccountQuestion = Strings.Format("account.pickQuestion", battletag);
            _accountCandidates = candidates;
            AccountSearch = "";
            ShowMatchingAccounts();
            Detail(StepAccount, Strings.Current["run.regionWaiting"]);

            while (true)
            {
                var answer = new AccountAnswer(null, true);
                if (candidates.Count > 0)
                {
                    _accountAnswer = new TaskCompletionSource<AccountAnswer?>();
                    answer = await Answered(_accountAnswer, shown => AccountVisibility = shown);
                    if (answer == null) return null;
                }

                if (answer.IsNew)
                {
                    var created = await AskNewAccount(battletag, candidates.Count > 0);
                    if (created != null) return answer with { Account = created };
                    if (Cancel.IsCancellationRequested) return null;
                    continue;
                }

                if (answer.Account is not { HasBattletag: true } account) return answer;

                RenameNotice = Strings.Format(
                    "account.renameNotice",
                    account.Battletag(),
                    battletag
                );
                _renameAnswer = new TaskCompletionSource<bool?>();
                var confirmed = await Answered(_renameAnswer, shown => RenameVisibility = shown);
                if (confirmed == null) return null;
                if (confirmed.Value) return answer;
            }
        }

        private void ShowMatchingAccounts()
        {
            AccountChoices = _accountCandidates
                .Where(account => BattlenetAccountGateway.Contains(account, _accountSearch))
                .Select(account => new AccountChoice(
                    account.DisplayName,
                    DescribeCandidate(account),
                    new RelayCommand(() => _accountAnswer?.TrySetResult(new AccountAnswer(account)))
                ))
                .ToList();
        }

        private static string DescribeCandidate(BattlenetAccount account)
        {
            var detail = account.HasBattletag ? account.Email : Strings.Current["account.noBattletag"];
            return account.Inactive ? $"{detail} \u00B7 {Strings.Current["account.archived"]}" : detail;
        }

        /// <summary>
        ///     Shows a question until it is answered. Cancelling the guide answers it with
        ///     <c>null</c>, for the reason given at <see cref="AskRegion" />.
        /// </summary>
        private async Task<T?> Answered<T>(TaskCompletionSource<T?> answer, Action<Visibility> show)
        {
            show(Visibility.Visible);
            await using var registration = Cancel.Token.Register(() => answer.TrySetResult(default));

            try
            {
                return await answer.Task;
            }
            finally
            {
                show(Visibility.Collapsed);
            }
        }

        /// <summary>
        ///     The chosen account under the battletag the game shows - a copy, so nothing in the
        ///     list changes before the values are saved.
        /// </summary>
        private static BattlenetAccount LinkAccount(
            BattlenetAccount chosen,
            string name,
            string discriminator,
            List<string> changes
        )
        {
            var linked = chosen.LinkedTo(name, discriminator);
            changes.Add(chosen.HasBattletag
                ? Strings.Format(
                    "change.battletagRenamed",
                    chosen.Battletag(),
                    linked.Battletag()
                )
                : Strings.Format("change.battletagFirst", linked.Battletag()));
            Log.Information(
                "Battletag {After} linked to {Before} by hand",
                linked.Battletag(),
                chosen.DisplayName
            );
            return linked;
        }

        /// <summary>
        ///     Which region the client is signed into.
        ///     <para>
        ///         <b>The game does not say.</b> Rank, heroes and currencies are stored per
        ///         region, the client is signed into exactly one - and on none of the calibrated
        ///         screens does it stand which one. Searched for on 22.08.2026: neither the main
        ///         menu nor the profile overlay shows it. So it is derived where it can be
        ///         derived, and asked where it cannot.
        ///     </para>
        ///     <list type="bullet">
        ///         <item>
        ///             <b>One region</b> on the account - that one, no question. This is the
        ///             normal case and the reason nothing is asked most of the time.
        ///         </item>
        ///         <item>
        ///             <b>Several</b> - ask, offering exactly those. The human knows which one
        ///             they logged into; the app does not.
        ///         </item>
        ///         <item>
        ///             <b>None</b> - ask, offering all three, and <b>add</b> the pick to the
        ///             account's Heroes of the Storm regions. Without that the write would be
        ///             invisible: the overview builds one row per played region, so data in a
        ///             region nobody plays has no row to appear in.
        ///         </item>
        ///     </list>
        ///     <para>
        ///         <b>Asked here and not in a window of its own.</b> A second dialog would take
        ///         the front in the middle of the run, and taking the front is the one thing this
        ///         flow cannot survive.
        ///     </para>
        ///     <para>
        ///         <c>null</c> means cancelled, and cancelled writes nothing.
        ///     </para>
        /// </summary>
        private async Task<BattlenetRegion?> ResolveRegion(BattlenetAccount account, List<string> changes)
        {
            var played = account.RegionsFor(Games.Hots);
            if (played.Count == 1) return played[0];

            var offered = played.Count > 0 ? played : BattlenetRegions.InDisplayOrder;
            var picked = await AskRegion(account, offered);
            if (picked == null) return null;

            if (played.Contains(picked.Value)) return picked;

            account.SetRegions(Games.Hots, played.Append(picked.Value));
            changes.Add(Strings.Format("change.regionAdded", picked.Value.DisplayName()));
            Log.Information("{Battletag}: Heroes of the Storm region {Region} added - " +
                            "it was read there", account.Battletag(), picked.Value);
            return picked;
        }

        /// <summary>
        ///     Shows the region buttons and waits for a click on one of them.
        ///     <para>
        ///         A <see cref="TaskCompletionSource{TResult}" /> and not a nested dialog: the
        ///         run is one <c>async</c> method from the first wait to the done marker, and a
        ///         blocking <c>ShowDialog</c> in the middle of it would be a second message loop
        ///         inside the one this window already runs in.
        ///     </para>
        ///     <para>
        ///         Cancelling the whole guide answers the question with <c>null</c> - otherwise
        ///         the button would do nothing while this is open, which is the one moment
        ///         somebody is most likely to press it.
        ///     </para>
        /// </summary>
        private async Task<BattlenetRegion?> AskRegion(BattlenetAccount account,
            IReadOnlyList<BattlenetRegion> offered)
        {
            RegionQuestion = Strings.Format("region.pickQuestion", account.Battletag());

            var pick = new RelayCommand<BattlenetRegion>(region => _regionAnswer?.TrySetResult(region));
            RegionChoices = offered
                .Select(region => new RegionChoice(
                    region.DisplayName(), region.ShortName(), region, pick))
                .ToList();

            _regionAnswer = new TaskCompletionSource<BattlenetRegion?>();
            RegionVisibility = Visibility.Visible;
            Detail(StepRegion, Strings.Current["run.regionWaiting"]);

            await using var registration = Cancel.Token.Register(() => _regionAnswer.TrySetResult(null));

            try
            {
                return await _regionAnswer.Task;
            }
            finally
            {
                RegionVisibility = Visibility.Collapsed;
                _regionAnswer = null;
            }
        }

        /// <summary>
        ///     Asks for e-mail and password of a new account, both optional. Without an e-mail
        ///     the account gets <see cref="BattlenetAccount.PlaceholderEmail" />; without either
        ///     <c>AccountCardViewModel</c> hides the start menu, and reading still works from
        ///     here. <c>null</c> means back or cancelled.
        /// </summary>
        private async Task<BattlenetAccount?> AskNewAccount(string battletag, bool canGoBack)
        {
            _newBattletag = battletag;
            NewAccountHint = Strings.Format("account.newHint", battletag);
            NewAccountBackVisibility = canGoBack ? Visibility.Visible : Visibility.Collapsed;
            NewAccountProblem = "";
            NewEmail = "";
            _newAccountAnswer = new TaskCompletionSource<BattlenetAccount?>();

            try
            {
                return await Answered(_newAccountAnswer, shown => NewAccountVisibility = shown);
            }
            finally
            {
                // Both hold the password, and this window stays open long after the question.
                NewPassword = "";
                _newAccountAnswer = null;
            }
        }

        /// <summary>
        ///     Answers the form with a new account, or leaves it open with a message: the e-mail
        ///     is the identity, so saving a taken one would replace the account that has it.
        /// </summary>
        private void CreateAccount()
        {
            var account = BattlenetAccount.FromClient(
                _newBattletag,
                NewEmail,
                NewPassword
            );
            if (_gateway.FindByEmail(account.Email) != null)
            {
                Log.Warning(
                    "{Battletag}: e-mail {Email} already belongs to another account - nothing created",
                    account.Battletag(),
                    account.Email
                );
                NewAccountProblem = Strings.Format("problem.runEmailTaken", account.Email);
                return;
            }

            _newAccountAnswer?.TrySetResult(account);
        }
    }
}

using System;
using System.Collections;
using Mmorpg.Client.Api;
using Mmorpg.Client.Core;
using Mmorpg.Client.Worlds;
using Mmorpg.WorldData.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Mmorpg.Client.Ui
{
    // The temporary LoginMenu screen: one card with a Log In and a Create Account tab, and the
    // DirectoryService connection below it. Log In takes an email or a username; it starts with the
    // last login name of this computer and puts the caret in the password. Tab moves between the
    // fields and Enter sends the open tab. A failed request shows its reason in the card. When
    // DirectoryService is busy, the card says so, counts down the answer's Retry-After, and sends the
    // request again by itself, as AuthBusyRetry allows; Esc, which the window manager hands the
    // screen also while a field has focus, a change to the form, or another tab stops it.
    public sealed class LoginMenuPanel : MonoBehaviour
    {
        private TextCatalog texts = TextCatalog.Empty(TextTableFormat.SourceLocale);
        private string notice = string.Empty;
        private string exitNotice = string.Empty;
        private ClientSession clientSession;
        private UiWindowManager windowManager;

        // Called by the composition root before the component is activated, with the client
        // session that a login signs in. A notice, such as that the client is out of date, shows in
        // the card and never blocks the form; so does the exit notice, why the client returned
        // here, such as a login of the account from another client.
        public void Initialize(
            UiWindowManager manager,
            ClientSession session,
            TextCatalog messageTexts,
            string clientNotice,
            string clientExitNotice)
        {
            windowManager = manager != null ? manager : throw new ArgumentNullException(nameof(manager));
            clientSession = session;
            texts = messageTexts;
            notice = clientNotice ?? string.Empty;
            exitNotice = clientExitNotice ?? string.Empty;
        }

        public const string ScreenName = "LoginMenu";

        // The local development account, filled in only in the Editor and development builds.
        private const string DevelopmentLogin = "player_one";
        private const string DevelopmentPassword = "TestPass123!";

        private readonly ClientOperationState operationState = new ClientOperationState();
        private readonly AuthBusyRetry busyRetry = new AuthBusyRetry();

        // What a busy answer sends again, and the progress line it shows meanwhile.
        private Func<IEnumerator> retryRoutine;
        private string retryProgress = string.Empty;
        private int shownSecondsLeft = -1;

        private ApiClient apiClient;
        private TemporaryEntryScreen screen;
        private CanvasGroup form;
        private Button logInTab;
        private Button registerTab;
        private RectTransform logInPage;
        private RectTransform registerPage;
        private TMP_InputField loginField;
        private TMP_InputField logInPasswordField;
        private TMP_InputField emailField;
        private TMP_InputField usernameField;
        private TMP_InputField registerPasswordField;
        private TextMeshProUGUI status;

        public bool IsRegistering { get; private set; }

        public bool IsBusy
        {
            get { return operationState.IsBusy; }
        }

        public string StatusText
        {
            get { return status != null ? status.text : string.Empty; }
        }

        public string NoticeText
        {
            get { return notice; }
        }

        public string ExitNoticeText
        {
            get { return exitNotice; }
        }

        // Whether a busy answer is waited out before the request goes again.
        public bool IsWaitingToRetry
        {
            get { return busyRetry.IsWaiting; }
        }

        // Shows the Create Account tab, or the Log In tab.
        public void ShowRegistration(bool registering)
        {
            IsRegistering = registering;
            busyRetry.Reset();
            if (form == null)
            {
                return;
            }

            logInPage.gameObject.SetActive(!registering);
            registerPage.gameObject.SetActive(registering);
            screen.SetTab(logInTab, !registering);
            screen.SetTab(registerTab, registering);
            SetStatus(string.Empty, windowManager.Panels.TextSecondary);
            FocusFirstEmpty();
        }

        // Sends the open tab: a login, or a registration that also logs in. A request the player
        // sends counts its busy answers from the start.
        public void Submit()
        {
            if (operationState.IsBusy)
            {
                return;
            }

            busyRetry.Reset();
            if (IsRegistering)
            {
                BeginAuthentication(RegisterRoutine, texts.Get("ui/login/creating-account"));
            }
            else
            {
                BeginAuthentication(LoginRoutine, texts.Get("ui/login/logging-in"));
            }
        }

        // Stops waiting to send a busy request again, as Esc or a change to the form does.
        public void CancelRetry()
        {
            if (!busyRetry.IsWaiting)
            {
                return;
            }

            busyRetry.Reset();
            shownSecondsLeft = -1;
            SetStatus(texts.Get("ui/login/busy-stopped"), windowManager.Panels.TextSecondary);
            ClientLog.Info(ClientLogCategory.Auth, "Stopped waiting to send the busy request again.");
        }

        private void Awake()
        {
            apiClient = new ApiClient(clientSession.Settings.RequestTimeoutSeconds);
        }

        private void Start()
        {
            BuildUi();
            ShowRegistration(false);
            windowManager.AddEscapeHandler(UiEscapeLevel.NothingOpen, StopRetryByEscape);
        }

        private void OnDestroy()
        {
            if (windowManager != null)
            {
                windowManager.RemoveEscapeHandler(StopRetryByEscape);
            }

            apiClient?.Dispose();
            screen?.Destroy();
        }

        // Esc stops the wait for a busy request, unless the request is on its way.
        private bool StopRetryByEscape()
        {
            if (!busyRetry.IsWaiting || operationState.IsBusy)
            {
                return false;
            }

            CancelRetry();
            return true;
        }

        private void Update()
        {
            if (screen != null && screen.ReadKeys() && !operationState.IsBusy)
            {
                Submit();
                return;
            }

            UpdateBusyRetry();
        }

        // Counts down a busy answer's wait on the status line and sends the request again once
        // it is due; Esc stops it.
        private void UpdateBusyRetry()
        {
            if (!busyRetry.IsWaiting || operationState.IsBusy)
            {
                return;
            }

            var now = Time.unscaledTimeAsDouble;
            if (busyRetry.IsDue(now))
            {
                busyRetry.BeginAttempt();
                shownSecondsLeft = -1;
                BeginAuthentication(retryRoutine, retryProgress);
                return;
            }

            var secondsLeft = busyRetry.SecondsLeft(now);
            if (secondsLeft != shownSecondsLeft)
            {
                shownSecondsLeft = secondsLeft;
                SetStatus(AccountEntryPresentation.BusyRetryText(busyRetry, now, texts), windowManager.Panels.WarningColor);
            }
        }

        private void BuildUi()
        {
            screen = TemporaryEntryScreen.Create(transform, ScreenName, windowManager.Panels);
            var card = screen.AddEntryPanel(screen.Root, "LoginCard", TemporaryEntryScreen.GameTitle, 496f);
            // Grow downwards so switching tabs or showing an error leaves the controls in place.
            card.pivot = new Vector2(0.5f, 1f);
            card.anchoredPosition = new Vector2(0f, 266f);
            form = card.gameObject.AddComponent<CanvasGroup>();
            if (notice.Length > 0)
            {
                screen.AddText(card, notice, 14, windowManager.Panels.WarningColor).gameObject.name = "Notice";
            }

            if (exitNotice.Length > 0)
            {
                screen.AddText(card, exitNotice, 14, windowManager.Panels.WarningColor).gameObject.name = "ExitNotice";
            }

            var tabs = screen.AddButtonRow(card, 42f);
            logInTab = screen.AddTab(tabs, texts.Get("ui/login/log-in"), () => ShowRegistration(false));
            registerTab = screen.AddTab(tabs, texts.Get("ui/login/create-account"), () => ShowRegistration(true));

            var debugBuild = Debug.isDebugBuild;
            var lastLogin = AccountEntryPreferences.LastLogin;
            logInPage = screen.AddPage(card, "LogInPage");
            loginField = screen.AddField(
                logInPage,
                texts.Get("ui/login/email-or-username"),
                lastLogin.Length > 0 ? lastLogin : (debugBuild ? DevelopmentLogin : string.Empty),
                texts.Get("ui/login/example-username"),
                TMP_InputField.ContentType.Standard,
                AccountEntryPresentation.EmailLimit,
                null);
            logInPasswordField = screen.AddField(
                logInPage,
                texts.Get("ui/login/password"),
                debugBuild ? DevelopmentPassword : string.Empty,
                texts.Get("ui/login/password"),
                TMP_InputField.ContentType.Password,
                AccountEntryPresentation.PasswordLimit,
                null);
            screen.AddSpace(logInPage, 6f, false);
            screen.AddMainButton(logInPage, texts.Get("ui/login/log-in"), Submit);

            registerPage = screen.AddPage(card, "RegisterPage");
            emailField = screen.AddField(
                registerPage,
                texts.Get("ui/login/email"),
                string.Empty,
                texts.Get("ui/login/example-email"),
                TMP_InputField.ContentType.EmailAddress,
                AccountEntryPresentation.EmailLimit,
                null);
            usernameField = screen.AddField(
                registerPage,
                texts.Get("ui/login/username"),
                string.Empty,
                texts.Get("ui/login/example-username"),
                TMP_InputField.ContentType.Standard,
                AccountEntryPresentation.UsernameLimit,
                texts.Get("ui/login/username-hint"));
            registerPasswordField = screen.AddField(
                registerPage,
                texts.Get("ui/login/password"),
                debugBuild ? DevelopmentPassword : string.Empty,
                texts.Get("ui/login/password"),
                TMP_InputField.ContentType.Password,
                AccountEntryPresentation.PasswordLimit,
                texts.Get("ui/login/password-hint"));
            screen.AddSpace(registerPage, 6f, false);
            screen.AddMainButton(registerPage, texts.Get("ui/login/create-account"), Submit);

            status = screen.AddText(card, string.Empty, 16, windowManager.Panels.TextSecondary);
            status.gameObject.name = "Status";
            status.alignment = TextAlignmentOptions.Center;
            foreach (var field in new[] { loginField, logInPasswordField, emailField, usernameField, registerPasswordField })
            {
                field.onValueChanged.AddListener(_ => CancelRetry());
            }

            BuildFooter();
        }

        // The footer: the connection, the environment and build, and, when the DirectoryService
        // address was overridden at start, a warning line that says so. The log gets the same
        // lines, so a started player shows them without a screen.
        private void BuildFooter()
        {
            var settings = clientSession.Settings;
            var connectionText = AccountEntryPresentation.ConnectionLine(
                settings.DirectoryServiceBaseUrl,
                settings.RequestTimeoutSeconds,
                settings.RealtimeTimeoutSeconds,
                texts);
            var buildText = AccountEntryPresentation.BuildLine(settings, texts);
            var overrideText = AccountEntryPresentation.OverrideLine(settings, texts);
            AddFooterLine("Connection", connectionText, windowManager.Panels.TextMuted, 16f, 32f);
            AddFooterLine("Build", buildText, windowManager.Panels.TextMuted, 48f, 24f);
            if (Debug.isDebugBuild)
            {
                AddFooterLine("Development", texts.Get("ui/login/development-client"),
                    windowManager.Panels.TextSecondary, overrideText.Length > 0 ? 96f : 72f, 24f);
            }

            if (overrideText.Length > 0)
            {
                AddFooterLine("AddressOverride", overrideText, windowManager.Panels.WarningColor, 72f, 24f);
            }

            ClientLog.Info(
                ClientLogCategory.Client,
                "Login screen shown. " + buildText + (overrideText.Length > 0 ? " " + overrideText : string.Empty)
                + " " + connectionText);
        }

        // A line across the bottom of the screen, from bottom up to bottom + height.
        private void AddFooterLine(string name, string text, Color color, float bottom, float height)
        {
            var line = windowManager.Panels.PanelText(
                UiFactory.Create(name, screen.Root).gameObject,
                text,
                13,
                FontStyles.Normal,
                TextAlignmentOptions.Center,
                color);
            HudText.Floating(line);
            UiFactory.Stretch(
                line.rectTransform,
                Vector2.zero,
                new Vector2(1f, 0f),
                new Vector2(16f, bottom),
                new Vector2(-16f, bottom + height));
        }

        private void FocusFirstEmpty()
        {
            if (IsRegistering)
            {
                TemporaryEntryScreen.Focus(emailField.text.Length == 0
                    ? emailField
                    : usernameField.text.Length == 0 ? usernameField : registerPasswordField);
            }
            else
            {
                TemporaryEntryScreen.Focus(loginField.text.Length == 0 ? loginField : logInPasswordField);
            }
        }

        private void BeginAuthentication(Func<IEnumerator> routine, string progress)
        {
            if (!operationState.TryBegin(ClientOperation.Authenticate))
            {
                return;
            }

            retryRoutine = routine;
            retryProgress = progress;
            SetStatus(progress, windowManager.Panels.TextSecondary);
            SetBusy(true);
            StartCoroutine(RunOperation(ClientOperation.Authenticate, routine()));
        }

        private IEnumerator RunOperation(ClientOperation operation, IEnumerator routine)
        {
            yield return routine;
            operationState.Complete(operation);
            SetBusy(false);
        }

        private IEnumerator RegisterRoutine()
        {
            var username = usernameField.text.Trim();
            ClientLog.Info(
                ClientLogCategory.Auth,
                "Validating registration details for username '" + username + "'.");

            var request = new RegisterAccountRequest
            {
                email = emailField.text.Trim(),
                username = username,
                password = registerPasswordField.text
            };

            yield return apiClient.Register(
                clientSession.Settings.DirectoryServiceBaseUrl,
                request,
                response => OnAuthSuccess(response, username, "registered and logged in"),
                error => SetError("Registration", error, registerPasswordField));
        }

        private IEnumerator LoginRoutine()
        {
            var login = loginField.text.Trim();
            ClientLog.Info(
                ClientLogCategory.Auth,
                "Validating login credentials for username '" + login + "'.");

            var request = new LoginAccountRequest
            {
                login = login,
                password = logInPasswordField.text
            };

            yield return apiClient.Login(
                clientSession.Settings.DirectoryServiceBaseUrl,
                request,
                response => OnAuthSuccess(response, login, "logged in"),
                error => SetError("Login", error, logInPasswordField));
        }

        private void OnAuthSuccess(AuthResponse response, string login, string action)
        {
            clientSession.SignIn(response);
            AccountEntryPreferences.RememberLogin(login);
            SetStatus(
                texts.Format("ui/login/logged-in", MessageArgument.Text("username", response.username)),
                windowManager.Panels.SuccessColor);
            ClientLog.Info(
                ClientLogCategory.Auth,
                "Account '" + response.username + "' (" + response.accountId + ") " + action + ".");
            ClientSceneLoader.LoadCharacterSelect();
        }

        private void SetError(string operation, ApiError error, TMP_InputField retryField)
        {
            var now = Time.unscaledTimeAsDouble;
            if (busyRetry.TrySchedule(error, now))
            {
                shownSecondsLeft = busyRetry.SecondsLeft(now);
                SetStatus(AccountEntryPresentation.BusyRetryText(busyRetry, now, texts), windowManager.Panels.WarningColor);
                ClientLog.Warning(
                    ClientLogCategory.Auth,
                    operation + " waits for a busy DirectoryService, retry " + busyRetry.Retries + " of "
                    + AuthBusyRetry.MaximumRetries + " in " + shownSecondsLeft + " s: " + error.ToDiagnostic());
                return;
            }

            SetStatus(
                AccountEntryPresentation.ErrorText(error, clientSession.Settings.DirectoryServiceBaseUrl, texts),
                windowManager.Panels.DangerColor);
            ClientLog.Error(ClientLogCategory.Auth, operation + " failed: " + error.ToDiagnostic());
            // The form is enabled again once the routine ends, so the field takes the caret then.
            StartCoroutine(FocusWhenIdle(retryField));
        }

        private IEnumerator FocusWhenIdle(TMP_InputField field)
        {
            while (operationState.IsBusy)
            {
                yield return null;
            }

            TemporaryEntryScreen.Focus(field);
        }

        private void SetBusy(bool busy)
        {
            if (form != null)
            {
                form.interactable = !busy;
            }
        }

        private void SetStatus(string text, Color color)
        {
            if (status == null)
            {
                return;
            }

            status.text = text ?? string.Empty;
            status.color = color;
            status.gameObject.SetActive(status.text.Length > 0);
        }
    }
}

// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Runtime;
using Android.Views;
using Android.Widget;
using AndroidX.AppCompat.App;
using AndroidX.Camera.Core;
using AndroidX.Camera.Lifecycle;
using AndroidX.Camera.Video;
using AndroidX.Camera.View;
using AndroidX.Core.App;
using AndroidX.Core.Content;
using AndroidX.Core.Util;
using ShotNoTrack.Core;
using ShotNoTrack.Services;

namespace ShotNoTrack.Android;

[Activity(
    Label = "Shot No Track Camera",
    Theme = "@style/MyTheme.NoActionBar",
    Exported = false,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize)]
public class CameraActivity : AppCompatActivity
{
    public const string ExtraBaseCount = "shotnotrack.camera.base_count";
    public const string ExtraSlotsPerBase = "shotnotrack.camera.slots_per_base";
    public const string ExtraSlotBodySize = "shotnotrack.camera.slot_body_size";
    public const string ExtraBaseIndex = "shotnotrack.camera.base_index";
    public const string ExtraSlotIndex = "shotnotrack.camera.slot_index";
    public const string ExtraInitialVideoMode = "shotnotrack.camera.initial_video_mode";
    public const string ExtraLockBase = "shotnotrack.camera.lock_base";
    public const string ExtraAllowedSlots = "shotnotrack.camera.allowed_slots";
    public const string ExtraHideTargetSelectors = "shotnotrack.camera.hide_targets";

    private const int CameraPermissionRequest = 1001;
    private const long MaxVideoBytesCap = 256L * 1024 * 1024;
    private const long MaxVideoDurationMillis = 10 * 60 * 1000;
    private const double NearLimitBytesFraction = 0.85;
    private const long NearLimitTimeRemainingMillis = 30_000;
    private const float BlackoutScreenBrightness = 0.0f;
    private const float SystemScreenBrightnessOverride = -1.0f;

    private FrameLayout? _root;
    private PreviewView? _previewView;
    private View? _blackoutView;
    private LinearLayout? _topPanel;
    private LinearLayout? _bottomPanel;
    private GradientDrawable? _bottomScrim;
    private Spinner? _baseSpinner;
    private Spinner? _slotSpinner;
    private ImageButton? _focusButton;
    private Button? _modeButton;
    private Button? _blackoutButton;
    private Button? _controlsButton;
    private CameraCaptureButtonView? _captureButton;
    private TextView? _statusText;
    private ImageCapture? _imageCapture;
    private VideoCapture? _videoCapture;
    private Recorder? _recorder;
    private Preview? _preview;
    private CameraSelector? _cameraSelector;
    private ProcessCameraProvider? _cameraProvider;
    private ICameraControl? _cameraControl;
    private View? _focusIndicator;
    private FrameLayout? _navOverlay;
    private LinearLayout? _navDrawer;
    private View? _navScrim;
    private View? _edgeSwipeView;
    private bool _navOpen;
    private bool _navDragging;
    private float _navDownRawX;
    private float _navDragProgress;
    private int _navDrawerWidthPx;
    private Recording? _recording;
    private Handler? _recordingTimerHandler;
    private string? _tempVideoPath;
    private TaskCompletionSource<bool>? _pendingVideoCleanup;
    private static CameraActivity? _current;
    private bool _videoMode;
    private bool _capturing;
    private bool _recordingInProgress;
    private bool _stoppingRecording;
    private bool _finalizing;
    private bool _nearLimitWarning;
    private bool _nearLimitToastShown;
    private bool _overflowPickerEnabled;
    private bool _overflowPromptVisible;
    private bool _discardRecording;
    private bool _destroyed;
    private bool _pinchActive;
    private bool _blackoutPreview;
    private bool _controlsHidden;
    private bool _focusTapCandidate;
    private float _focusDownX;
    private float _focusDownY;
    private float _pinchStartDistance = 1f;
    private float _pinchStartZoom;
    private float _linearZoom;
    private long _recordingStartedAtMs;
    private long _maxVideoBytes = MaxVideoBytesCap;
    private long _recordingFileSizeLimit = MaxVideoBytesCap;
    private int _slotsPerBase = 1;
    private int _slotBodySize = 2 * 1024 * 1024;
    private bool _lockBase;
    private bool _hideTargetSelectors;
    private HashSet<int>? _allowedSlots;
    private int[] _slotChoices = Array.Empty<int>();
    private int _pendingBaseIndex;
    private int _pendingSlotIndex;
    private int _pendingMaxSlots;
    private readonly List<int> _confirmedShardSlots = new();
    private byte[]? _pendingOverflowBytes;

    protected override void OnResume()
    {
        base.OnResume();
        AndroidScreenshotProtection.ApplyCurrentPreference(this);
        AndroidAccessibilityPrivacy.ApplyCurrentPreferenceToNonOobeActivity(this);
        AndroidTapjackingProtection.ApplyCurrentPreferenceToActivity(this);
        ApplyWindowBrightness(_blackoutPreview);
    }

    protected override void OnPause()
    {
        ApplyWindowBrightness(false);
        base.OnPause();
    }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        global::System.Threading.Volatile.Write(ref _current, this);

        Title = Localization.Current.CameraTitle;
        AndroidScreenshotProtection.ApplyCurrentPreference(this);
        Window?.AddFlags(WindowManagerFlags.KeepScreenOn);

        var intent = Intent;
        var baseCount = Math.Clamp(intent?.GetIntExtra(ExtraBaseCount, 1) ?? 1, 1, 32);
        var slotsPerBase = Math.Clamp(intent?.GetIntExtra(ExtraSlotsPerBase, 1) ?? 1, 1, 128);
        const int fallbackSlotBodySize = 2 * 1024 * 1024;
        var slotBodySize = Math.Clamp(
            intent?.GetIntExtra(ExtraSlotBodySize, fallbackSlotBodySize) ?? fallbackSlotBodySize,
            VaultLayout.MinSlotBodySize,
            VaultLayout.MaxSlotBodySize);
        _slotsPerBase = slotsPerBase;
        _slotBodySize = slotBodySize;
        var initialBase = Math.Clamp(intent?.GetIntExtra(ExtraBaseIndex, 0) ?? 0, 0, baseCount - 1);
        var initialSlot = Math.Clamp(intent?.GetIntExtra(ExtraSlotIndex, 0) ?? 0, 0, slotsPerBase - 1);
        _videoMode = intent?.GetBooleanExtra(ExtraInitialVideoMode, false) ?? false;
        _lockBase = intent?.GetBooleanExtra(ExtraLockBase, false) ?? false;
        _hideTargetSelectors = intent?.GetBooleanExtra(ExtraHideTargetSelectors, false) ?? false;
        var allowedExtra = intent?.GetIntArrayExtra(ExtraAllowedSlots);
        if (allowedExtra is not null)
        {
            _allowedSlots = new HashSet<int>();
            foreach (var slot in allowedExtra)
            {
                if (slot >= 0 && slot < slotsPerBase)
                {
                    _allowedSlots.Add(slot);
                }
            }
        }

        var slotChoices = new List<int>();
        for (var slot = 0; slot < slotsPerBase; slot++)
        {
            if (_allowedSlots is null || _allowedSlots.Contains(slot))
            {
                slotChoices.Add(slot);
            }
        }

        if (slotChoices.Count == 0)
        {
            SetResult(Result.Canceled);
            Finish();
            return;
        }

        _slotChoices = slotChoices.ToArray();
        if (!_slotChoices.Contains(initialSlot))
        {
            initialSlot = _slotChoices[0];
        }

        _maxVideoBytes = Math.Min(
            MaxVideoBytesCap,
            Math.Max(1L, (long)slotBodySize * slotsPerBase));

        var root = new FrameLayout(this);
        _root = root;

        _previewView = new PreviewView(this);
        _previewView.Touch += OnPreviewTouch;
        root.AddView(
            _previewView,
            new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent,
                ViewGroup.LayoutParams.MatchParent));

        _blackoutView = new View(this);
        _blackoutView.SetBackgroundColor(Color.Black);
        _blackoutView.Clickable = true;
        _blackoutView.Focusable = false;
        _blackoutView.Touch += OnPreviewTouch;
        _blackoutView.Visibility = ViewStates.Gone;
        root.AddView(
            _blackoutView,
            new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent,
                ViewGroup.LayoutParams.MatchParent));

        // Edge-swipe target for the navigation drawer. It stays transparent
        // and below the top/bottom controls so it never blocks them.
        _edgeSwipeView = new View(this);
        _edgeSwipeView.SetBackgroundColor(Color.Transparent);
        _edgeSwipeView.Clickable = true;
        _edgeSwipeView.Touch += OnEdgeSwipeTouch;
        var edgeParams = new FrameLayout.LayoutParams(
            Dp(24),
            ViewGroup.LayoutParams.MatchParent,
            GravityFlags.Left);
        root.AddView(_edgeSwipeView, edgeParams);

        var topPanel = new LinearLayout(this) { Orientation = Orientation.Vertical };
        _topPanel = topPanel;
        topPanel.Background = CreateRoundedDrawable("#CC141415", 18, "#24FFFFFF", 1);
        topPanel.SetPadding(Dp(12), Dp(12), Dp(12), Dp(10));

        var selectors = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        selectors.SetGravity(GravityFlags.CenterVertical);
        _baseSpinner = CreateSpinner(
            Enumerable.Range(0, baseCount).Select(i => $"Base {i:00}").ToList(),
            initialBase);
        var baseBox = CreateSelectorBox("BASE", _baseSpinner);
        var baseParams = new LinearLayout.LayoutParams(0, Dp(58), 1f);
        baseParams.RightMargin = Dp(8);
        selectors.AddView(baseBox, baseParams);

        _slotSpinner = CreateSpinner(
            _slotChoices.Select(i => $"Slot {i:00}").ToList(),
            Array.IndexOf(_slotChoices, initialSlot));
        var slotBox = CreateSelectorBox("SLOT", _slotSpinner);
        selectors.AddView(slotBox, new LinearLayout.LayoutParams(0, Dp(58), 1f));

        if (_hideTargetSelectors)
        {
            selectors.Visibility = ViewStates.Gone;
        }
        else
        {
            topPanel.AddView(selectors);
        }

        var hintRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        hintRow.SetGravity(GravityFlags.CenterVertical);

        var focusHint = new TextView(this)
        {
            Text = Localization.Current.CameraFocusHint,
        };
        focusHint.SetTextColor(Color.ParseColor("#FFA1A1AA"));
        focusHint.TextSize = 11;
        focusHint.SetPadding(Dp(4), Dp(8), 0, 0);
        hintRow.AddView(
            focusHint,
            new LinearLayout.LayoutParams(
                0,
                ViewGroup.LayoutParams.WrapContent,
                1f));

        var blackoutLabel = Localization.Current.CameraBlackoutEnable;
        _blackoutButton = new Button(this);
        _blackoutButton.SetAllCaps(false);
        _blackoutButton.TextSize = 11;
        _blackoutButton.SetTextColor(Color.White);
        _blackoutButton.SetPadding(Dp(8), 0, Dp(8), 0);
        _blackoutButton.SetBackgroundDrawable(CreateRoundedDrawable("#CC171719", 16, "#2EFFFFFF", 1));
        _blackoutButton.Text = blackoutLabel;
        _blackoutButton.ContentDescription = blackoutLabel;
        _blackoutButton.Click += (_, _) => ToggleBlackoutPreview();
        var blackoutParams = new LinearLayout.LayoutParams(Dp(100), Dp(40));
        blackoutParams.TopMargin = Dp(4);
        hintRow.AddView(_blackoutButton, blackoutParams);

        var controlsLabel = Localization.Current.CameraHideControls;
        _controlsButton = new Button(this);
        _controlsButton.SetAllCaps(false);
        _controlsButton.TextSize = 11;
        _controlsButton.SetTextColor(Color.White);
        _controlsButton.SetPadding(Dp(8), 0, Dp(8), 0);
        _controlsButton.SetBackgroundDrawable(CreateRoundedDrawable("#CC171719", 16, "#2EFFFFFF", 1));
        _controlsButton.Text = controlsLabel;
        _controlsButton.ContentDescription = controlsLabel;
        _controlsButton.Visibility = ViewStates.Gone;
        _controlsButton.Click += (_, _) => SetControlsHidden(true);
        var controlsParams = new LinearLayout.LayoutParams(Dp(100), Dp(40));
        controlsParams.TopMargin = Dp(4);
        controlsParams.LeftMargin = Dp(6);
        hintRow.AddView(_controlsButton, controlsParams);
        topPanel.AddView(
            hintRow,
            new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent,
                ViewGroup.LayoutParams.WrapContent));

        var topParams = new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.WrapContent,
            GravityFlags.Top);
        topParams.LeftMargin = Dp(16);
        topParams.RightMargin = Dp(16);
        topParams.TopMargin = Dp(32);
        root.AddView(topPanel, topParams);

        var bottomPanel = new LinearLayout(this) { Orientation = Orientation.Vertical };
        _bottomPanel = bottomPanel;
        bottomPanel.SetGravity(GravityFlags.CenterHorizontal);
        var scrim = new GradientDrawable(
            GradientDrawable.Orientation.TopBottom,
            new[]
            {
                Color.ParseColor("#000F0F10").ToArgb(),
                Color.ParseColor("#E60F0F10").ToArgb(),
            });
        _bottomScrim = scrim;
        bottomPanel.Background = scrim;
        bottomPanel.SetPadding(Dp(16), Dp(36), Dp(16), Dp(32));

        _statusText = new TextView(this)
        {
            Text = string.Empty,
            Gravity = GravityFlags.Center,
        };
        _statusText.SetTextColor(Color.ParseColor("#FFF0B8B2"));
        _statusText.TextSize = 13;
        _statusText.SetPadding(0, 0, 0, Dp(10));
        _statusText.Visibility = ViewStates.Gone;
        bottomPanel.AddView(
            _statusText,
            new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent,
                ViewGroup.LayoutParams.WrapContent));

        var buttonRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        buttonRow.SetGravity(GravityFlags.Center);

        _focusButton = new ImageButton(this);
        _focusButton.SetImageResource(Resource.Drawable.ic_focus);
        _focusButton.SetBackgroundDrawable(CreateRoundedDrawable("#CC171719", 26, "#2EFFFFFF", 1));
        _focusButton.SetPadding(Dp(14), Dp(14), Dp(14), Dp(14));
        _focusButton.ContentDescription = Localization.Current.CameraFocusButton;
        _focusButton.Click += (_, _) => FocusAtCenter();
        buttonRow.AddView(_focusButton, new LinearLayout.LayoutParams(Dp(52), Dp(52)));

        _captureButton = new CameraCaptureButtonView(this);
        _captureButton.Click += (_, _) => OnCaptureButtonClick();
        var captureParams = new LinearLayout.LayoutParams(Dp(88), Dp(88));
        captureParams.LeftMargin = Dp(24);
        captureParams.RightMargin = Dp(24);
        buttonRow.AddView(_captureButton, captureParams);

        _modeButton = new Button(this);
        _modeButton.SetAllCaps(false);
        _modeButton.TextSize = 12;
        _modeButton.SetTextColor(Color.White);
        _modeButton.SetPadding(Dp(8), 0, Dp(8), 0);
        _modeButton.SetBackgroundDrawable(CreateRoundedDrawable("#CC171719", 22, "#2EFFFFFF", 1));
        _modeButton.Click += (_, _) => ToggleMode();
        buttonRow.AddView(_modeButton, new LinearLayout.LayoutParams(Dp(120), Dp(44)));

        bottomPanel.AddView(
            buttonRow,
            new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent,
                ViewGroup.LayoutParams.WrapContent));

        var bottomParams = new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.WrapContent,
            GravityFlags.Bottom | GravityFlags.CenterHorizontal);
        root.AddView(bottomPanel, bottomParams);

        _navOverlay = BuildNavigationOverlay();
        root.AddView(
            _navOverlay,
            new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent,
                ViewGroup.LayoutParams.MatchParent));

        SetContentView(root);
        AndroidAccessibilityPrivacy.ApplyCurrentPreferenceToNonOobeActivity(this);
        AndroidTapjackingProtection.ApplyCurrentPreferenceToActivity(this);
        UpdateModeUi();
        UpdateBlackoutUi();

        if (ContextCompat.CheckSelfPermission(this, global::Android.Manifest.Permission.Camera) != Permission.Granted)
        {
            ActivityCompat.RequestPermissions(
                this,
                new[] { global::Android.Manifest.Permission.Camera },
                CameraPermissionRequest);
        }
        else
        {
            StartCamera();
        }
    }

    public override void OnRequestPermissionsResult(
        int requestCode,
        string[] permissions,
        Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);

        if (requestCode != CameraPermissionRequest)
        {
            return;
        }

        if (grantResults.Length > 0 && grantResults[0] == Permission.Granted)
        {
            StartCamera();
        }
        else
        {
            Toast.MakeText(this, Localization.Current.CameraPermissionDenied, ToastLength.Short)?.Show();
            SetResult(Result.Canceled);
            Finish();
        }
    }

    private LinearLayout CreateSelectorBox(string labelText, Spinner spinner)
    {
        var box = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        box.Background = CreateRoundedDrawable("#CC171719", 14, "#26FFFFFF", 1);
        box.SetGravity(GravityFlags.CenterVertical);
        box.SetPadding(Dp(12), Dp(6), Dp(8), Dp(6));

        var texts = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var label = new TextView(this) { Text = labelText };
        label.SetTextColor(Color.ParseColor("#FF71717A"));
        label.TextSize = 10;
        texts.AddView(label);
        texts.AddView(spinner, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            Dp(28)));
        box.AddView(texts, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1f));

        var chevron = new ImageView(this);
        chevron.SetImageResource(Resource.Drawable.ic_chevron_down);
        box.AddView(chevron, new LinearLayout.LayoutParams(Dp(18), Dp(18)));
        return box;
    }

    private GradientDrawable CreateRoundedDrawable(
        string fillColor,
        int cornerRadiusDp,
        string? strokeColor = null,
        int strokeDp = 0)
    {
        var drawable = new GradientDrawable();
        drawable.SetColor(Color.ParseColor(fillColor));
        drawable.SetCornerRadius(Dp(cornerRadiusDp));
        if (strokeColor is not null && strokeDp > 0)
        {
            drawable.SetStroke(Dp(strokeDp), Color.ParseColor(strokeColor));
        }

        return drawable;
    }

    private Spinner CreateSpinner(IList<string> items, int selectedIndex)
    {
        var spinner = new Spinner(this);
        spinner.Background = null;
        spinner.SetPadding(0, 0, 0, 0);
        var adapter = new ArrayAdapter<string>(this, Resource.Layout.camera_spinner_item, items);
        adapter.SetDropDownViewResource(Resource.Layout.camera_spinner_dropdown_item);
        spinner.Adapter = adapter;
        spinner.SetSelection(Math.Clamp(selectedIndex, 0, Math.Max(0, items.Count - 1)));
        return spinner;
    }

    private FrameLayout BuildNavigationOverlay()
    {
        var overlay = new FrameLayout(this) { Visibility = ViewStates.Gone };

        _navScrim = new View(this);
        _navScrim.SetBackgroundColor(Color.ParseColor("#99000000"));
        _navScrim.Clickable = true;
        _navScrim.Click += (_, _) => CloseNavigationDrawer();
        overlay.AddView(
            _navScrim,
            new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent,
                ViewGroup.LayoutParams.MatchParent));

        var screenWidth = Resources?.DisplayMetrics?.WidthPixels ?? Dp(360);
        _navDrawerWidthPx = Math.Max(Dp(160), screenWidth / 2);

        var drawer = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var background = new GradientDrawable();
        background.SetColor(Color.ParseColor("#FF171719"));
        var radius = (float)Dp(20);
        background.SetCornerRadii(new[] { 0f, 0f, radius, radius, radius, radius, 0f, 0f });
        drawer.Background = background;
        drawer.SetPadding(Dp(20), Dp(32), Dp(20), Dp(20));
        drawer.TranslationX = -_navDrawerWidthPx;

        var brand = new TextView(this) { Text = "SHOT NO TRACK" };
        brand.SetTextColor(Color.ParseColor("#FFFAFAFA"));
        brand.TextSize = 16;
        brand.SetTypeface(Typeface.Default, TypefaceStyle.Bold);
        drawer.AddView(brand);

        var subtitle = new TextView(this) { Text = Localization.Current.CameraTitle };
        subtitle.SetTextColor(Color.ParseColor("#FFA1A1AA"));
        subtitle.TextSize = 12;
        subtitle.SetPadding(0, Dp(4), 0, Dp(16));
        drawer.AddView(subtitle);

        var divider = new View(this);
        divider.SetBackgroundColor(Color.ParseColor("#14FFFFFF"));
        drawer.AddView(
            divider,
            new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(1)));

        var navList = new LinearLayout(this) { Orientation = Orientation.Vertical };
        navList.SetPadding(0, Dp(16), 0, 0);

        var vaultItem = CreateNavItem(
            Localization.Current.NavVault,
            Resource.Drawable.ic_vault,
            active: false,
            onClick: () =>
            {
                CloseNavigationDrawerImmediately();
                Finish();
            });
        navList.AddView(
            vaultItem,
            new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(52)));

        var cameraItem = CreateNavItem(
            Localization.Current.NavCamera,
            Resource.Drawable.ic_photo_camera,
            active: true,
            onClick: CloseNavigationDrawer);
        var cameraParams = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            Dp(52));
        cameraParams.TopMargin = Dp(8);
        navList.AddView(cameraItem, cameraParams);
        drawer.AddView(navList);

        var drawerParams = new FrameLayout.LayoutParams(
            _navDrawerWidthPx,
            ViewGroup.LayoutParams.MatchParent,
            GravityFlags.Left);
        overlay.AddView(drawer, drawerParams);
        _navDrawer = drawer;
        _navOverlay = overlay;
        return overlay;
    }

    private LinearLayout CreateNavItem(
        string label,
        int iconResource,
        bool active,
        Action onClick)
    {
        var item = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        item.Clickable = true;
        item.Focusable = true;
        item.SetGravity(GravityFlags.CenterVertical);
        item.SetPadding(Dp(14), 0, Dp(14), 0);
        item.Background = CreateRoundedDrawable(active ? "#FF1B2A42" : "#00000000", 12);

        var icon = new ImageView(this);
        icon.SetImageResource(iconResource);
        item.AddView(icon, new LinearLayout.LayoutParams(Dp(22), Dp(22)));

        var text = new TextView(this) { Text = label };
        text.TextSize = 14;
        text.SetTextColor(active
            ? Color.ParseColor("#FFA8C7FF")
            : Color.ParseColor("#FFFAFAFA"));
        text.SetPadding(Dp(12), 0, 0, 0);
        item.AddView(text);
        item.Click += (_, _) => onClick();
        return item;
    }

    private void OnEdgeSwipeTouch(object? sender, View.TouchEventArgs e)
    {
        var motionEvent = e.Event;
        if (motionEvent is null)
        {
            return;
        }

        switch (motionEvent.ActionMasked)
        {
            case MotionEventActions.Down:
                if (_navOpen || _capturing || _finalizing)
                {
                    e.Handled = true;
                    return;
                }

                _navDownRawX = motionEvent.RawX;
                _navDragging = false;
                _navDragProgress = 0f;
                e.Handled = true;
                break;
            case MotionEventActions.Move:
                if (_capturing || _finalizing)
                {
                    e.Handled = true;
                    return;
                }

                var deltaX = motionEvent.RawX - _navDownRawX;
                if (!_navDragging && deltaX > Dp(10))
                {
                    _navDragging = true;
                    if (_navOverlay is not null)
                    {
                        _navOverlay.Visibility = ViewStates.Visible;
                    }
                }

                if (_navDragging && _navDrawer is not null && _navScrim is not null)
                {
                    _navDragProgress = Math.Clamp(deltaX / Math.Max(1, _navDrawerWidthPx), 0f, 1f);
                    _navDrawer.TranslationX = (_navDragProgress - 1f) * _navDrawerWidthPx;
                    _navScrim.Alpha = _navDragProgress;
                }

                e.Handled = true;
                break;
            case MotionEventActions.Up:
            case MotionEventActions.Cancel:
                if (_navDragging)
                {
                    SnapNavigationDrawer(_navDragProgress >= 0.35f);
                    _navDragging = false;
                }
                else if (_navOverlay is not null && !_navOpen)
                {
                    _navOverlay.Visibility = ViewStates.Gone;
                }

                e.Handled = true;
                break;
        }
    }

    private void SnapNavigationDrawer(bool open)
    {
        var overlay = _navOverlay;
        var drawer = _navDrawer;
        var scrim = _navScrim;
        if (overlay is null || drawer is null || scrim is null)
        {
            return;
        }

        _navOpen = open;
        overlay.Visibility = ViewStates.Visible;
        drawer.Animate()?.TranslationX(open ? 0 : -_navDrawerWidthPx).SetDuration(180).Start();
        var scrimAnimator = scrim.Animate();
        if (scrimAnimator is not null)
        {
            scrimAnimator.Alpha(open ? 1f : 0f).SetDuration(180).Start();
        }

        if (!open)
        {
            _root?.PostDelayed(
                () =>
                {
                    if (!_navOpen && _navOverlay is not null)
                    {
                        _navOverlay.Visibility = ViewStates.Gone;
                    }
                },
                200);
        }
    }

    private void CloseNavigationDrawer()
    {
        if (!_navOpen && _navOverlay?.Visibility != ViewStates.Visible)
        {
            return;
        }

        SnapNavigationDrawer(false);
    }

    private void CloseNavigationDrawerImmediately()
    {
        _navOpen = false;
        _navDragging = false;
        _navDragProgress = 0f;
        if (_navDrawer is not null)
        {
            _navDrawer.TranslationX = -_navDrawerWidthPx;
        }

        if (_navScrim is not null)
        {
            _navScrim.Alpha = 0f;
        }

        if (_navOverlay is not null)
        {
            _navOverlay.Visibility = ViewStates.Gone;
        }
    }

    private void StartCamera()
    {
        var future = ProcessCameraProvider.GetInstance(this);
        future.AddListener(
            new RunnableAction(StartCameraOnMainThread),
            ContextCompat.GetMainExecutor(this));
    }

    private void StartCameraOnMainThread()
    {
        try
        {
            // Both calls return the same singleton future; the listener is
            // invoked after it completes.
            var cameraProvider = (ProcessCameraProvider?)ProcessCameraProvider.GetInstance(this).Get()
                ?? throw new InvalidOperationException("Camera provider is unavailable.");
            _cameraProvider = cameraProvider;
            _cameraSelector = CameraSelector.DefaultBackCamera
                ?? throw new InvalidOperationException("No back camera is available.");
            var previewView = _previewView
                ?? throw new InvalidOperationException("Preview view is unavailable.");

            _preview = new Preview.Builder().Build();
            _preview.SurfaceProvider = previewView.SurfaceProvider;
            BindUseCases();
            UpdateModeUi();
        }
        catch
        {
            Toast.MakeText(this, Localization.Current.CameraStartFailed, ToastLength.Long)?.Show();
            SetResult(Result.Canceled);
            Finish();
        }
    }

    private void BindUseCases()
    {
        var cameraProvider = _cameraProvider;
        var selector = _cameraSelector;
        var preview = _preview;
        if (cameraProvider is null || selector is null || preview is null)
        {
            return;
        }

        cameraProvider.UnbindAll();
        _imageCapture = null;
        _videoCapture = null;
        _recorder = null;
        _cameraControl = null;

        if (_videoMode)
        {
            var recorder = new Recorder.Builder()
                .SetQualitySelector(QualitySelector.From(
                    Quality.Hd,
                    FallbackStrategy.LowerQualityOrHigherThan(Quality.Sd)))
                .SetTargetVideoEncodingBitRate(MediaSlotSizing.DefaultVideoEncodingBitRate)
                .Build();
            var videoCapture = VideoCapture.WithOutput(recorder);
            _recorder = recorder;
            _videoCapture = videoCapture;
            var camera = cameraProvider.BindToLifecycle(this, selector, preview, videoCapture);
            _cameraControl = camera?.CameraControl;
        }
        else
        {
            var imageCapture = new ImageCapture.Builder()
                .SetCaptureMode(ImageCapture.CaptureModeMinimizeLatency)
                .SetTargetResolution(new global::Android.Util.Size(1280, 720))
                .SetJpegQuality(80)
                .Build();
            _imageCapture = imageCapture;
            var camera = cameraProvider.BindToLifecycle(this, selector, preview, imageCapture);
            _cameraControl = camera?.CameraControl;
        }

        // Preserve the user's current pinch zoom across photo/video rebinds.
        ApplyCurrentZoom();
    }

    private void UpdateModeUi()
    {
        var localization = Localization.Current;
        var controlsHidden = _blackoutPreview && _controlsHidden;
        var mode = _videoMode ? CameraCaptureMode.Video : CameraCaptureMode.Photo;
        if (_modeButton is not null)
        {
            _modeButton.Text = localization.CameraModeButton(mode);
            _modeButton.Visibility = controlsHidden ? ViewStates.Invisible : ViewStates.Visible;
            _modeButton.Enabled = !_capturing && !_finalizing;
            _modeButton.Alpha = _modeButton.Enabled ? 1f : 0.45f;
        }

        if (_captureButton is not null)
        {
            _captureButton.VideoMode = _videoMode;
            _captureButton.Recording = _recordingInProgress;
            var captureEnabled = !_finalizing &&
                (!_capturing || (_recordingInProgress && !_stoppingRecording));
            _captureButton.Enabled = captureEnabled;
            // Keep the shutter above the black overlay and clickable even when
            // controls are hidden; alpha only hides its drawing, not hit-testing.
            _captureButton.Alpha = controlsHidden ? 0f : (captureEnabled ? 1f : 0.45f);
            _captureButton.ContentDescription = _videoMode
                ? (_recordingInProgress
                    ? (_nearLimitWarning ? localization.CameraStopNowButton : localization.CameraStopButton)
                    : localization.CameraRecordButton)
                : localization.CameraCaptureButton;
        }

        if (_focusButton is not null)
        {
            _focusButton.Visibility = controlsHidden ? ViewStates.Invisible : ViewStates.Visible;
            _focusButton.Enabled = !_capturing && !_finalizing;
            _focusButton.Alpha = _focusButton.Enabled ? 1f : 0.45f;
        }

        if (_statusText is not null)
        {
            _statusText.Alpha = controlsHidden ? 0f : 1f;
        }

        if (_baseSpinner is not null)
        {
            _baseSpinner.Enabled = !_lockBase && !_capturing && !_finalizing;
        }

        if (_slotSpinner is not null)
        {
            _slotSpinner.Enabled = !_capturing && !_finalizing;
        }

        if (!_recordingInProgress && !_finalizing && _statusText is not null)
        {
            _statusText.Visibility = ViewStates.Gone;
        }
    }

    private void ToggleMode()
    {
        if (_capturing || _finalizing || _recordingInProgress)
        {
            return;
        }

        _videoMode = !_videoMode;
        try
        {
            BindUseCases();
            UpdateModeUi();
        }
        catch
        {
            _videoMode = !_videoMode;
            try
            {
                BindUseCases();
            }
            catch
            {
                // The original mode's bind error is handled by StartCamera or a later retry.
            }

            UpdateModeUi();
            Toast.MakeText(this, Localization.Current.CameraStartFailed, ToastLength.Long)?.Show();
        }
    }

    private void OnCaptureButtonClick()
    {
        if (_videoMode)
        {
            if (_recordingInProgress)
            {
                StopRecording();
            }
            else
            {
                ShowVideoConfirmationDialog();
            }

            return;
        }

        CapturePhoto();
    }

    private void OnPreviewTouch(object? sender, View.TouchEventArgs e)
    {
        var motionEvent = e.Event;
        if (motionEvent is null)
        {
            return;
        }

        var action = motionEvent.ActionMasked;
        switch (action)
        {
            case MotionEventActions.Down:
                _pinchActive = false;
                _focusTapCandidate = !_capturing && !_finalizing;
                _focusDownX = motionEvent.GetX();
                _focusDownY = motionEvent.GetY();
                break;
            case MotionEventActions.PointerDown:
                _focusTapCandidate = false;
                BeginPinch(motionEvent);
                break;
            case MotionEventActions.Move:
                if (motionEvent.PointerCount >= 2)
                {
                    _focusTapCandidate = false;
                    if (!_pinchActive)
                    {
                        BeginPinch(motionEvent);
                    }

                    UpdatePinch(motionEvent);
                }
                else if (_focusTapCandidate)
                {
                    var dx = motionEvent.GetX() - _focusDownX;
                    var dy = motionEvent.GetY() - _focusDownY;
                    var slop = Dp(12);
                    if (dx * dx + dy * dy > slop * slop)
                    {
                        _focusTapCandidate = false;
                    }
                }

                break;
            case MotionEventActions.PointerUp:
                // Restart only if two fingers remain; the next Move event
                // recomputes span from the remaining pointers.
                EndPinch();
                break;
            case MotionEventActions.Up:
                if (_focusTapCandidate && motionEvent.PointerCount == 1)
                {
                    FocusAt(_focusDownX, _focusDownY);
                }

                _focusTapCandidate = false;
                EndPinch();
                break;
            case MotionEventActions.Cancel:
                _focusTapCandidate = false;
                EndPinch();
                break;
        }

        e.Handled = true;
    }

    private void BeginPinch(MotionEvent motionEvent)
    {
        if (motionEvent.PointerCount < 2)
        {
            _pinchActive = false;
            return;
        }

        var dx = motionEvent.GetX(0) - motionEvent.GetX(1);
        var dy = motionEvent.GetY(0) - motionEvent.GetY(1);
        var distance = MathF.Sqrt(dx * dx + dy * dy);
        if (distance < 1f)
        {
            _pinchActive = false;
            return;
        }

        _pinchActive = true;
        _pinchStartDistance = distance;
        _pinchStartZoom = _linearZoom;
    }

    private void UpdatePinch(MotionEvent motionEvent)
    {
        if (!_pinchActive || motionEvent.PointerCount < 2)
        {
            return;
        }

        var dx = motionEvent.GetX(0) - motionEvent.GetX(1);
        var dy = motionEvent.GetY(0) - motionEvent.GetY(1);
        var distance = MathF.Sqrt(dx * dx + dy * dy);
        if (distance < 1f)
        {
            return;
        }

        var scale = distance / _pinchStartDistance;
        var target = Math.Clamp(_pinchStartZoom + (scale - 1f) * 0.85f, 0f, 1f);
        ApplyLinearZoom(target);
    }

    private void EndPinch()
    {
        _pinchActive = false;
        _pinchStartDistance = 1f;
    }

    private void ApplyLinearZoom(float linearZoom)
    {
        var clamped = Math.Clamp(linearZoom, 0f, 1f);
        if (MathF.Abs(clamped - _linearZoom) < 0.002f)
        {
            return;
        }

        _linearZoom = clamped;
        ApplyCurrentZoom();
    }

    private void ToggleBlackoutPreview()
    {
        if (_destroyed)
        {
            return;
        }

        _blackoutPreview = !_blackoutPreview;
        UpdateBlackoutUi();
    }

    private void SetBlackoutPreview(bool enabled)
    {
        if (_blackoutPreview == enabled)
        {
            return;
        }

        _blackoutPreview = enabled;
        UpdateBlackoutUi();
    }

    private void UpdateBlackoutUi()
    {
        if (!_blackoutPreview)
        {
            _controlsHidden = false;
        }

        if (_blackoutView is not null)
        {
            _blackoutView.Visibility = _blackoutPreview ? ViewStates.Visible : ViewStates.Gone;
        }

        if (_blackoutButton is not null)
        {
            var label = _blackoutPreview
                ? Localization.Current.CameraBlackoutDisable
                : Localization.Current.CameraBlackoutEnable;
            _blackoutButton.Text = label;
            _blackoutButton.ContentDescription = label;
        }

        ApplyWindowBrightness(_blackoutPreview);
        UpdateControlsUi();
    }

    private void SetControlsHidden(bool hidden)
    {
        if (!_blackoutPreview)
        {
            hidden = false;
        }

        if (_controlsHidden == hidden)
        {
            return;
        }

        _controlsHidden = hidden;
        UpdateControlsUi();
    }

    private void ToggleControlsVisibility()
    {
        if (!_blackoutPreview)
        {
            return;
        }

        SetControlsHidden(!_controlsHidden);
    }

    private void UpdateControlsUi()
    {
        var controlsVisible = !_controlsHidden;
        if (_topPanel is not null)
        {
            _topPanel.Visibility = controlsVisible ? ViewStates.Visible : ViewStates.Invisible;
        }

        if (_bottomPanel is not null)
        {
            _bottomPanel.Background = controlsVisible ? _bottomScrim : null;
        }

        if (_controlsButton is not null)
        {
            _controlsButton.Visibility = _blackoutPreview && controlsVisible
                ? ViewStates.Visible
                : ViewStates.Gone;
        }

        UpdateModeUi();
    }

    private void ApplyWindowBrightness(bool blackout)
    {
        var window = Window;
        if (window is null)
        {
            return;
        }

        try
        {
            var attributes = window.Attributes;
            if (attributes is null)
            {
                return;
            }

            var target = blackout
                ? BlackoutScreenBrightness
                : SystemScreenBrightnessOverride;
            if (MathF.Abs(attributes.ScreenBrightness - target) < 0.0001f)
            {
                return;
            }

            attributes.ScreenBrightness = target;
            window.Attributes = attributes;
        }
        catch
        {
            // Some vendor builds reject window attribute changes; the black
            // overlay still hides the preview without changing system brightness.
        }
    }

    private void ApplyCurrentZoom()
    {
        var cameraControl = _cameraControl;
        if (cameraControl is null)
        {
            return;
        }

        try
        {
            cameraControl.SetLinearZoom(_linearZoom);
        }
        catch
        {
            // Some cameras do not support zoom, or zoom calls race with rebinding.
        }
    }

    private void FocusAtCenter()
    {
        var previewView = _previewView;
        if (previewView is null || previewView.Width <= 0 || previewView.Height <= 0)
        {
            return;
        }

        FocusAt(previewView.Width / 2f, previewView.Height / 2f);
    }

    private void FocusAt(float x, float y)
    {
        var cameraControl = _cameraControl;
        var meteringPointFactory = _previewView?.MeteringPointFactory;
        if (cameraControl is null || meteringPointFactory is null)
        {
            return;
        }

        try
        {
            var point = meteringPointFactory.CreatePoint(x, y);
            var action = new FocusMeteringAction.Builder(
                point,
                FocusMeteringAction.FlagAf | FocusMeteringAction.FlagAe).Build();
            cameraControl.StartFocusAndMetering(action);
            ShowFocusIndicator(x, y);
        }
        catch
        {
            // Focus failures (for example, camera no longer bound) must not crash capture.
        }
    }

    private void ShowFocusIndicator(float x, float y)
    {
        var root = _root;
        if (root is null)
        {
            return;
        }

        if (_focusIndicator is not null)
        {
            root.RemoveView(_focusIndicator);
        }

        var size = Dp(56);
        var indicator = new CameraFocusReticleView(this);

        var layoutParams = new FrameLayout.LayoutParams(size, size);
        layoutParams.LeftMargin = Math.Max(0, (int)x - size / 2);
        layoutParams.TopMargin = Math.Max(0, (int)y - size / 2);
        _focusIndicator = indicator;
        root.AddView(indicator, layoutParams);
        indicator.Animate()?.Alpha(0f).SetStartDelay(550).SetDuration(250).Start();

        root.PostDelayed(
            () =>
            {
                if (ReferenceEquals(_focusIndicator, indicator))
                {
                    root.RemoveView(indicator);
                    _focusIndicator = null;
                }
            },
            850);
    }

    private void CapturePhoto()
    {
        var imageCapture = _imageCapture;
        if (_capturing || imageCapture is null)
        {
            return;
        }

        _capturing = true;
        _pendingBaseIndex = _baseSpinner?.SelectedItemPosition ?? 0;
        _pendingSlotIndex = GetSelectedSlotIndex();
        UpdateModeUi();
        try
        {
            imageCapture.TakePicture(
                ContextCompat.GetMainExecutor(this),
                new CaptureCallback(OnPhotoCaptured, _ => OnPhotoCaptureError()));
        }
        catch
        {
            OnPhotoCaptureError();
        }
    }

    private void OnPhotoCaptured(byte[] jpeg)
    {
        if (_destroyed)
        {
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(jpeg);
            return;
        }

        byte[] sanitized;
        try
        {
            sanitized = JpegSanitizer.Sanitize(jpeg);
        }
        catch
        {
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(jpeg);
            _capturing = false;
            UpdateModeUi();
            Toast.MakeText(
                this,
                Localization.Current.PhotoSanitizationFailed,
                ToastLength.Long)?.Show();
            return;
        }

        // Never keep the original EXIF-bearing buffer around; only the
        // sanitized JPEG crosses the in-process bridge to the vault writer.
        System.Security.Cryptography.CryptographicOperations.ZeroMemory(jpeg);
        _capturing = false;
        CameraCaptureBridge.Clear();
        CameraCaptureBridge.PendingData = sanitized;
        CameraCaptureBridge.PendingMode = CameraCaptureMode.Photo;
        CameraCaptureBridge.PendingBaseIndex = _pendingBaseIndex;
        CameraCaptureBridge.PendingSlotIndex = _pendingSlotIndex;
        CameraCaptureBridge.PendingMaxSlots = 0;
        SetResult(Result.Ok);
        Finish();
    }

    private void OnPhotoCaptureError()
    {
        _capturing = false;
        UpdateModeUi();
        Toast.MakeText(this, Localization.Current.CaptureFailed, ToastLength.Long)?.Show();
    }

    private void ShowVideoConfirmationDialog(string? initialText = null)
    {
        if (_capturing || _finalizing || _recordingInProgress)
        {
            return;
        }

        var baseIndex = _baseSpinner?.SelectedItemPosition ?? 0;
        var startSlot = GetSelectedSlotIndex();
        var availableSlots = GetAvailableSlotsFrom(startSlot);
        if (availableSlots <= 0)
        {
            Toast.MakeText(
                this,
                Localization.Current.CameraStartFailed,
                ToastLength.Long)?.Show();
            return;
        }

        var localization = Localization.Current;

        var layout = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var horizontalPadding = Dp(20);
        layout.SetPadding(horizontalPadding, Dp(8), horizontalPadding, 0);

        var message = new TextView(this)
        {
            Text = _hideTargetSelectors
                ? localization.CameraVideoConfirmMessageSimple(availableSlots)
                : localization.CameraVideoConfirmMessage(baseIndex, startSlot, availableSlots),
        };
        message.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 14);
        layout.AddView(message);

        var label = new TextView(this)
        {
            Text = localization.CameraVideoMaxSlotsLabel,
        };
        label.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 14);
        label.SetPadding(0, Dp(12), 0, Dp(4));
        layout.AddView(label);

        var input = new EditText(this)
        {
            InputType = global::Android.Text.InputTypes.ClassNumber,
            Hint = localization.CameraVideoMaxSlotsHint(availableSlots),
        };
        layout.AddView(input);

        var estimate = new TextView(this);
        estimate.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 13);
        estimate.SetPadding(0, Dp(8), 0, 0);
        layout.AddView(estimate);

        var maxDurationSeconds = (int)(MaxVideoDurationMillis / 1000);
        void UpdateEstimate(string text)
        {
            if (int.TryParse(text.Trim(), out var maxSlots) &&
                maxSlots >= 1 &&
                maxSlots <= availableSlots)
            {
                var maxBytes = Math.Min(
                    MaxVideoBytesCap,
                    MediaSlotSizing.GetMaxMediaBytes(maxSlots, _slotBodySize));
                var estimatedSeconds = MediaSlotSizing.EstimateVideoSeconds(
                    maxBytes,
                    maxDurationSeconds);
                estimate.Text = localization.CameraVideoEstimatedDuration(estimatedSeconds);
            }
            else
            {
                estimate.Text = localization.CameraVideoEstimatePrompt(availableSlots);
            }
        }

        if (!string.IsNullOrEmpty(initialText))
        {
            input.Text = initialText;
        }

        UpdateEstimate(initialText ?? string.Empty);
        input.AddTextChangedListener(new EstimateTextWatcher(UpdateEstimate));

        var builder = new global::Android.App.AlertDialog.Builder(this)
            .SetTitle(localization.CameraVideoConfirmTitle)
            .SetView(layout)
            .SetNegativeButton(localization.CancelButton, (_, _) => { })
            .SetPositiveButton(localization.CameraVideoConfirmButton, (_, _) =>
            {
                var text = (input.Text ?? string.Empty).Trim();
                if (!int.TryParse(text, out var maxSlots) ||
                    maxSlots < 1 ||
                    maxSlots > availableSlots)
                {
                    Toast.MakeText(
                        this,
                        localization.CameraVideoMaxSlotsInvalid(1, availableSlots),
                        ToastLength.Long)?.Show();
                    // Positive-button clicks dismiss the AlertDialog; reopen it
                    // with the same target and entered text until valid.
                    ShowVideoConfirmationDialog(text);
                    return;
                }

                StartRecording(baseIndex, startSlot, maxSlots);
            });
        SecureDialog(builder.Show());
    }

    private void StartRecording(int baseIndex, int startSlot, int maxSlots)
    {
        if (_capturing || _finalizing || _recordingInProgress)
        {
            return;
        }

        if (_videoCapture is null || _recorder is null)
        {
#if DEBUG
            global::Android.Util.Log.Error(
                "ShotNoTrack",
                $"StartRecording skipped: videoCapture={_videoCapture is not null}, recorder={_recorder is not null}, mode={_videoMode}");
#endif
            Toast.MakeText(
                this,
                Localization.Current.CaptureFailed,
                ToastLength.Long)?.Show();
            return;
        }

        string? path = null;
        try
        {
            ZeroPendingOverflowBytes();
            _overflowPickerEnabled = AppPreferences.VideoOverflowSlotPickerEnabled;
            _confirmedShardSlots.Clear();
            for (var i = 1; i < maxSlots; i++)
            {
                _confirmedShardSlots.Add(startSlot + i);
            }

            var maxVideoBytes = Math.Min(
                MaxVideoBytesCap,
                MediaSlotSizing.GetMaxMediaBytes(maxSlots, _slotBodySize));
            var allowedSlotCount = _allowedSlots?.Count ?? _slotsPerBase;
            var hardLimit = _overflowPickerEnabled
                ? Math.Min(
                    MaxVideoBytesCap,
                    MediaSlotSizing.GetMaxMediaBytes(allowedSlotCount, _slotBodySize))
                : maxVideoBytes;
            var directory = CacheDir?.AbsolutePath ?? FilesDir?.AbsolutePath
                ?? throw new InvalidOperationException("Temporary directory is unavailable.");
            Directory.CreateDirectory(directory);
            path = System.IO.Path.Combine(directory, $"snt-rec-{Guid.NewGuid():N}.mp4");
            var optionsBuilder = new FileOutputOptions.Builder(new Java.IO.File(path));
            optionsBuilder.SetDurationLimitMillis(MaxVideoDurationMillis);
            optionsBuilder.SetFileSizeLimitReturnJavaLangObject(hardLimit);
            var outputOptions = optionsBuilder.Build();

            _pendingBaseIndex = baseIndex;
            _pendingSlotIndex = startSlot;
            _pendingMaxSlots = maxSlots;
            _maxVideoBytes = maxVideoBytes;
            _recordingFileSizeLimit = hardLimit;
            _tempVideoPath = path;
            BeginPendingVideoCleanupTracking();
            _recordingInProgress = true;
            _stoppingRecording = false;
            _nearLimitWarning = false;
            _nearLimitToastShown = false;
            _overflowPromptVisible = false;
            _discardRecording = false;
            _capturing = true;
            _recordingStartedAtMs = SystemClock.ElapsedRealtime();
            if (_statusText is not null)
            {
                _statusText.Text = Localization.Current.CameraPreparingRecording;
                _statusText.Visibility = ViewStates.Visible;
            }

            UpdateModeUi();
            var pending = _recorder.PrepareRecording(this, outputOptions);
            _recording = pending.Start(
                ContextCompat.GetMainExecutor(this),
                new RecordingEventConsumer(OnVideoRecordEvent));
            if (_recording is null)
            {
                throw new InvalidOperationException("Recorder did not start.");
            }
        }
        catch (Exception ex)
        {
#if DEBUG
            global::Android.Util.Log.Error(
                "ShotNoTrack",
                "StartRecording failed: " + ex);
#else
            _ = ex;
            global::Android.Util.Log.Error("ShotNoTrack", "StartRecording failed.");
#endif
            _recording = null;
            _recordingInProgress = false;
            _stoppingRecording = false;
            _overflowPromptVisible = false;
            _discardRecording = false;
            _capturing = false;
            _tempVideoPath = null;
            _confirmedShardSlots.Clear();
            if (!string.IsNullOrEmpty(path))
            {
                ScheduleVideoFileCleanup(path);
            }
            else
            {
                CompletePendingVideoCleanup(Volatile.Read(ref _pendingVideoCleanup));
            }

            UpdateModeUi();
            Toast.MakeText(this, Localization.Current.CaptureFailed, ToastLength.Long)?.Show();
        }
    }

    private void StopRecording()
    {
        if (!_recordingInProgress || _stoppingRecording)
        {
            return;
        }

        _stoppingRecording = true;
        UpdateModeUi();
        try
        {
            _recording?.Stop();
        }
        catch
        {
            CancelVideoRecording();
        }
    }

    private void OnVideoRecordEvent(Java.Lang.Object? value)
    {
        if (value is null)
        {
            return;
        }

        var className = value.Class?.Name ?? string.Empty;
#if DEBUG
        global::Android.Util.Log.Info("ShotNoTrack", "VideoRecordEvent: " + className);
#endif
        if (className.EndsWith("VideoRecordEvent$Start", StringComparison.Ordinal))
        {
            if (_destroyed)
            {
                return;
            }

            _recordingStartedAtMs = SystemClock.ElapsedRealtime();
            StartRecordingTimer();
            UpdateModeUi();
            return;
        }

        if (!className.EndsWith("VideoRecordEvent$Finalize", StringComparison.Ordinal))
        {
            return;
        }

        VideoRecordEvent.Finalize? finalize = null;
        try
        {
            finalize = value.JavaCast<VideoRecordEvent.Finalize>();
        }
        catch
        {
            // Handled below as a finalize error.
        }

        if (_destroyed || IsFinishing || IsDestroyed)
        {
            // The Activity may be finishing (for example Danger Mode stress
            // exit), but Finalize still tells us the Recorder has released the
            // file. Close it and clean up only now, after the last write.
            HandleVideoFinalizeAfterDestroy();
            return;
        }

        if (finalize is null)
        {
            CancelVideoRecording();
            return;
        }

        HandleVideoFinalize(finalize.Error, finalize.Cause?.Message);
    }

    private void HandleVideoFinalizeAfterDestroy()
    {
        StopRecordingTimer();
        var recording = _recording;
        _recording = null;
        if (recording is not null)
        {
            try
            {
                recording.Close();
            }
            catch
            {
                // Best-effort close; cleanup below still runs.
            }
        }

        var path = _tempVideoPath;
        _tempVideoPath = null;
        _recordingInProgress = false;
        _stoppingRecording = false;
        _capturing = false;
        _discardRecording = false;
        _finalizing = false;
        _confirmedShardSlots.Clear();
        _pendingMaxSlots = 0;
        ZeroPendingOverflowBytes();

        if (!string.IsNullOrEmpty(path))
        {
            ScheduleVideoFileCleanup(path);
        }
        else
        {
            CompletePendingVideoCleanup(Volatile.Read(ref _pendingVideoCleanup));
        }
    }

    private void HandleVideoFinalize(int error, string? message)
    {
#if DEBUG
        global::Android.Util.Log.Info(
            "ShotNoTrack",
            $"VideoRecordEvent Finalize error={error} message={message}");
#else
        _ = message;
#endif
        StopRecordingTimer();
        // Finalize means the Recorder has finished writing; close the recording
        // before reading or overwriting/deleting the file so no writer can race
        // with cleanup.
        var recording = _recording;
        _recording = null;
        if (recording is not null)
        {
            try
            {
                recording.Close();
            }
            catch
            {
                // Best-effort close; no further writes are expected after Finalize.
            }
        }

        var path = _tempVideoPath;
        _tempVideoPath = null;
        _recordingInProgress = false;
        _stoppingRecording = false;
        _nearLimitWarning = false;
        _nearLimitToastShown = false;
        _overflowPromptVisible = false;
        var discardRequested = _discardRecording;
        _discardRecording = false;

        if (discardRequested)
        {
            if (!string.IsNullOrEmpty(path))
            {
                ScheduleVideoFileCleanup(path);
            }
            else
            {
                CompletePendingVideoCleanup(Volatile.Read(ref _pendingVideoCleanup));
            }

            _confirmedShardSlots.Clear();
            _pendingMaxSlots = 0;
            _capturing = false;
            _finalizing = false;
            if (_statusText is not null)
            {
                _statusText.Visibility = ViewStates.Gone;
            }

            UpdateModeUi();
            Toast.MakeText(
                this,
                Localization.Current.CameraRecordingDiscarded,
                ToastLength.Long)?.Show();
            return;
        }

        var success = error == VideoRecordEvent.Finalize.ErrorNone &&
            !string.IsNullOrEmpty(path) &&
            File.Exists(path);
        if (!success)
        {
            _capturing = false;
            _confirmedShardSlots.Clear();
            if (!string.IsNullOrEmpty(path))
            {
                ScheduleVideoFileCleanup(path);
            }
            else
            {
                CompletePendingVideoCleanup(Volatile.Read(ref _pendingVideoCleanup));
            }

            if (_statusText is not null)
            {
                _statusText.Visibility = ViewStates.Gone;
            }

            UpdateModeUi();
            Toast.MakeText(
                this,
                Localization.Current.CameraVideoFinalizeError,
                ToastLength.Long)?.Show();
            return;
        }

        _finalizing = true;
        UpdateModeUi();
        if (_statusText is not null)
        {
            _statusText.Text = Localization.Current.CameraPreparingRecording;
            _statusText.Visibility = ViewStates.Visible;
        }

        var baseIndex = _pendingBaseIndex;
        var slotIndex = _pendingSlotIndex;
        var maxFileBytes = _recordingFileSizeLimit;
        var finalizePath = path!;
        var cleanupTcs = Volatile.Read(ref _pendingVideoCleanup);
        Task.Run(() => ReadZeroAndDeleteVideo(finalizePath, maxFileBytes))
            .ContinueWith(
                task =>
                {
                    // The file is already overwritten/deleted in the task's
                    // finally block; release any Danger Mode exit waiter before
                    // handing bytes back to the UI activity.
                    CompletePendingVideoCleanup(cleanupTcs);
                    RunOnUiThread(() => CompleteVideoHandoff(task, baseIndex, slotIndex));
                },
                TaskScheduler.Default);
    }

    private static byte[] ReadZeroAndDeleteVideo(string path, long maxBytes)
    {
        try
        {
            var length = new FileInfo(path).Length;
            if (length <= 0 || length > maxBytes || length > int.MaxValue)
            {
                throw new InvalidOperationException(
                    "Video output is empty or exceeds the vault/slot capacity.");
            }

            return File.ReadAllBytes(path);
        }
        finally
        {
            AndroidVideoTempCleanup.OverwriteAndDeleteFile(path);
        }
    }

    private void CompleteVideoHandoff(
        Task<byte[]> task,
        int baseIndex,
        int slotIndex)
    {
        if (_destroyed || IsFinishing || IsDestroyed)
        {
            if (task.Status == TaskStatus.RanToCompletion)
            {
                System.Security.Cryptography.CryptographicOperations.ZeroMemory(task.Result);
            }

            _finalizing = false;
            return;
        }

        if (task.Status != TaskStatus.RanToCompletion)
        {
            ResetAfterVideoReadFailure();
            return;
        }

        var bytes = task.Result;
        if (bytes.Length == 0)
        {
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(bytes);
            ResetAfterVideoReadFailure();
            return;
        }

        var requiredSlots = MediaSlotSizing.GetRequiredSlots(bytes.Length, _slotBodySize);
        var allowedSlots = 1 + _confirmedShardSlots.Count;
        if (requiredSlots > allowedSlots)
        {
            var neededExtra = requiredSlots - allowedSlots;
            var available = GetAvailableExtraSlots();
            if (!_overflowPickerEnabled || available.Count < neededExtra)
            {
                System.Security.Cryptography.CryptographicOperations.ZeroMemory(bytes);
                var errorMessage = _overflowPickerEnabled
                    ? Localization.Current.CameraVideoOverflowNoSpace(neededExtra, available.Count)
                    : Localization.Current.MediaExceedsConfirmedSlots(requiredSlots, allowedSlots);
                ResetAfterVideoReadFailure(errorMessage);
                return;
            }

            _pendingOverflowBytes = bytes;
            ShowOverflowSlotDialog(
                neededExtra,
                requiredSlots,
                allowedSlots,
                available,
                selected =>
                {
                    _pendingOverflowBytes = null;
                    AppendExtraSlots(selected);
                    _pendingMaxSlots = 1 + _confirmedShardSlots.Count;
                    FinishVideoHandoff(bytes, baseIndex, slotIndex);
                },
                () =>
                {
                    _pendingOverflowBytes = null;
                    System.Security.Cryptography.CryptographicOperations.ZeroMemory(bytes);
                    ResetAfterVideoDiscarded();
                });
            return;
        }

        FinishVideoHandoff(bytes, baseIndex, slotIndex);
    }

    private void FinishVideoHandoff(byte[] bytes, int baseIndex, int slotIndex)
    {
        var maxSlots = 1 + _confirmedShardSlots.Count;
        _pendingMaxSlots = maxSlots;
        CameraCaptureBridge.Clear();
        CameraCaptureBridge.PendingData = bytes;
        CameraCaptureBridge.PendingMode = CameraCaptureMode.Video;
        CameraCaptureBridge.PendingBaseIndex = baseIndex;
        CameraCaptureBridge.PendingSlotIndex = slotIndex;
        CameraCaptureBridge.PendingMaxSlots = maxSlots;
        CameraCaptureBridge.PendingShardSlots = _confirmedShardSlots.ToArray();
        SetResult(Result.Ok);
        Finish();
    }

    private void ResetAfterVideoReadFailure(string? safeReason = null)
    {
        _finalizing = false;
        _capturing = false;
        _overflowPromptVisible = false;
        _discardRecording = false;
        if (_statusText is not null)
        {
            _statusText.Visibility = ViewStates.Gone;
        }

        UpdateModeUi();
        var message = safeReason is null
            ? Localization.Current.CaptureFailed
            : Localization.Current.CaptureFailedWithReason(safeReason);
        Toast.MakeText(this, message, ToastLength.Long)?.Show();
    }

    private void ResetAfterVideoDiscarded()
    {
        _finalizing = false;
        _capturing = false;
        _overflowPromptVisible = false;
        _discardRecording = false;
        _confirmedShardSlots.Clear();
        _pendingMaxSlots = 0;
        if (_statusText is not null)
        {
            _statusText.Visibility = ViewStates.Gone;
        }

        UpdateModeUi();
        Toast.MakeText(
            this,
            Localization.Current.CameraRecordingDiscarded,
            ToastLength.Long)?.Show();
    }

    private void CancelVideoRecording()
    {
        StopRecordingTimer();
        var recording = _recording;
        _recording = null;
        if (recording is not null)
        {
            try
            {
                recording.Close();
            }
            catch
            {
                // Best-effort close before cleanup.
            }
        }

        var path = _tempVideoPath;
        _tempVideoPath = null;
        _recordingInProgress = false;
        _stoppingRecording = false;
        _nearLimitWarning = false;
        _nearLimitToastShown = false;
        _overflowPromptVisible = false;
        _discardRecording = false;
        _capturing = false;
        _confirmedShardSlots.Clear();
        ZeroPendingOverflowBytes();
        if (!string.IsNullOrEmpty(path))
        {
            ScheduleVideoFileCleanup(path);
        }
        else
        {
            CompletePendingVideoCleanup(Volatile.Read(ref _pendingVideoCleanup));
        }

        if (_statusText is not null)
        {
            _statusText.Visibility = ViewStates.Gone;
        }

        UpdateModeUi();
        Toast.MakeText(this, Localization.Current.CaptureFailed, ToastLength.Long)?.Show();
    }

    private List<int> GetAvailableExtraSlots()
    {
        var allocated = new HashSet<int>(_confirmedShardSlots) { _pendingSlotIndex };
        var available = new List<int>();
        for (var slot = 0; slot < _slotsPerBase; slot++)
        {
            if ((_allowedSlots is null || _allowedSlots.Contains(slot)) &&
                !allocated.Contains(slot))
            {
                available.Add(slot);
            }
        }

        return available;
    }

    private int GetSelectedSlotIndex()
    {
        var position = _slotSpinner?.SelectedItemPosition ?? -1;
        if (position >= 0 && position < _slotChoices.Length)
        {
            return _slotChoices[position];
        }

        return _slotChoices.Length > 0 ? _slotChoices[0] : 0;
    }

    private int GetAvailableSlotsFrom(int startSlot)
    {
        if (_allowedSlots is null)
        {
            return Math.Max(1, _slotsPerBase - startSlot);
        }

        var count = 0;
        for (var slot = startSlot; slot < _slotsPerBase; slot++)
        {
            if (!_allowedSlots.Contains(slot))
            {
                break;
            }

            count++;
        }

        return count;
    }

    private void AppendExtraSlots(IReadOnlyList<int> selectedSlots)
    {
        foreach (var slot in selectedSlots)
        {
            if (slot >= 0 && slot < _slotsPerBase && !_confirmedShardSlots.Contains(slot))
            {
                _confirmedShardSlots.Add(slot);
            }
        }
    }

    private bool TryPauseRecording()
    {
        if (_recording is null)
        {
            return false;
        }

        try
        {
            _recording.Pause();
            return true;
        }
        catch (Exception ex)
        {
#if DEBUG
            global::Android.Util.Log.Warn("ShotNoTrack", "Recording pause failed: " + ex.Message);
#else
            _ = ex;
#endif
            return false;
        }
    }

    private void TryResumeRecording()
    {
        try
        {
            _recording?.Resume();
        }
        catch (Exception ex)
        {
#if DEBUG
            global::Android.Util.Log.Warn("ShotNoTrack", "Recording resume failed: " + ex.Message);
#else
            _ = ex;
#endif
        }
    }

    private void DiscardCurrentRecording()
    {
        StopRecordingTimer();
        _nearLimitWarning = false;
        _nearLimitToastShown = false;
        _overflowPromptVisible = false;
        if (_recording is null)
        {
            ResetAfterVideoDiscarded();
            return;
        }

        _discardRecording = true;
        _stoppingRecording = true;
        UpdateModeUi();
        try
        {
            _recording.Stop();
        }
        catch
        {
            _discardRecording = false;
            CancelVideoRecording();
        }
    }

    private void ShowOverflowSlotDialogForRecording(
        int neededExtra,
        int requiredSlots,
        int allowedSlots,
        bool paused)
    {
        var available = GetAvailableExtraSlots();
        ShowOverflowSlotDialog(
            neededExtra,
            requiredSlots,
            allowedSlots,
            available,
            selected =>
            {
                AppendExtraSlots(selected);
                _pendingMaxSlots = 1 + _confirmedShardSlots.Count;
                _maxVideoBytes = Math.Min(
                    MaxVideoBytesCap,
                    MediaSlotSizing.GetMaxMediaBytes(_pendingMaxSlots, _slotBodySize));
                _nearLimitWarning = false;
                _nearLimitToastShown = false;
                _overflowPromptVisible = false;
                if (paused)
                {
                    TryResumeRecording();
                }

                UpdateModeUi();
                Toast.MakeText(
                    this,
                    Localization.Current.CameraVideoOverflowAdded(selected.Count, _pendingMaxSlots),
                    ToastLength.Long)?.Show();
                StartRecordingTimer();
            },
            () =>
            {
                _overflowPromptVisible = false;
                DiscardCurrentRecording();
            });
    }

    private void ShowOverflowSlotDialog(
        int neededExtra,
        int requiredSlots,
        int allowedSlots,
        IReadOnlyList<int> available,
        Action<List<int>> onSelected,
        Action onDiscard)
    {
        var localization = Localization.Current;
        var layout = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var horizontalPadding = Dp(20);
        layout.SetPadding(horizontalPadding, Dp(8), horizontalPadding, 0);

        var messageText = localization.CameraVideoOverflowMessage(
            _pendingBaseIndex,
            _pendingSlotIndex,
            allowedSlots,
            requiredSlots,
            neededExtra);
        if (available.Count < neededExtra)
        {
            messageText += "\n\n" + localization.CameraVideoOverflowNoSpace(
                neededExtra,
                available.Count);
        }

        var message = new TextView(this) { Text = messageText };
        message.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 14);
        layout.AddView(message);

        var slotListLayout = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var checks = new List<(int Slot, CheckBox Box)>();
        foreach (var slot in available)
        {
            var checkBox = new CheckBox(this) { Text = $"Slot {slot:00}" };
            checks.Add((slot, checkBox));
            slotListLayout.AddView(checkBox);
        }

        var scroll = new ScrollView(this);
        scroll.AddView(slotListLayout);
        var listHeight = Math.Min(Dp(300), Math.Max(Dp(72), available.Count * Dp(48)));
        layout.AddView(
            scroll,
            new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, listHeight));

        var builder = new global::Android.App.AlertDialog.Builder(this)
            .SetTitle(localization.CameraVideoOverflowTitle)
            .SetView(layout)
            .SetCancelable(false)
            .SetNegativeButton(localization.CameraVideoStopDiscardButton, (_, _) => onDiscard());
        if (available.Count >= neededExtra)
        {
            builder.SetPositiveButton(localization.CameraVideoOverflowConfirmButton, (_, _) =>
            {
                var selected = new List<int>();
                foreach (var (slot, box) in checks)
                {
                    if (box.Checked)
                    {
                        selected.Add(slot);
                    }
                }

                selected.Sort();
                if (selected.Count < neededExtra)
                {
                    Toast.MakeText(
                        this,
                        localization.CameraVideoOverflowSelectEnough(neededExtra),
                        ToastLength.Long)?.Show();
                    ShowOverflowSlotDialog(
                        neededExtra,
                        requiredSlots,
                        allowedSlots,
                        available,
                        onSelected,
                        onDiscard);
                    return;
                }

                onSelected(selected);
            });
        }

        SecureDialog(builder.Show());
    }

    private void ZeroPendingOverflowBytes()
    {
        var pending = _pendingOverflowBytes;
        _pendingOverflowBytes = null;
        if (pending is not null)
        {
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(pending);
        }
    }

    private void StartRecordingTimer()
    {
        StopRecordingTimer();
        var handler = new Handler(Looper.MainLooper!);
        _recordingTimerHandler = handler;
        UpdateRecordingTimer();
    }

    private void UpdateRecordingTimer()
    {
        if (!_recordingInProgress || _destroyed)
        {
            return;
        }

        var elapsedMillis = Math.Max(0, SystemClock.ElapsedRealtime() - _recordingStartedAtMs);
        var elapsedSeconds = (int)(elapsedMillis / 1000);
        var timeRemainingMillis = Math.Max(0, MaxVideoDurationMillis - elapsedMillis);
        var bytesRecorded = TryGetRecordingBytes();
        if (_overflowPickerEnabled && !_overflowPromptVisible && bytesRecorded > 0)
        {
            var recordedLength = (int)Math.Min(bytesRecorded, int.MaxValue);
            var requiredSlots = MediaSlotSizing.GetRequiredSlots(recordedLength, _slotBodySize);
            var allowedSlots = 1 + _confirmedShardSlots.Count;
            if (requiredSlots > allowedSlots)
            {
                StopRecordingTimer();
                _overflowPromptVisible = true;
                var paused = TryPauseRecording();
                ShowOverflowSlotDialogForRecording(
                    requiredSlots - allowedSlots,
                    requiredSlots,
                    allowedSlots,
                    paused);
                return;
            }
        }

        var bytesRemaining = Math.Max(0, _maxVideoBytes - bytesRecorded);
        var bytesFraction = _maxVideoBytes > 0 ? (double)bytesRecorded / _maxVideoBytes : 1.0;
        var nearLimit = bytesFraction >= NearLimitBytesFraction ||
            timeRemainingMillis <= NearLimitTimeRemainingMillis;
        if (nearLimit && _statusText is not null)
        {
            var remainingMiB = bytesRemaining / (1024.0 * 1024.0);
            var remainingSeconds = (int)Math.Ceiling(timeRemainingMillis / 1000.0);
            _statusText.Text = Localization.Current.CameraRecordingNearLimitStatus(
                elapsedSeconds,
                remainingMiB,
                remainingSeconds);
            _statusText.Visibility = ViewStates.Visible;
            if (!_nearLimitWarning)
            {
                _nearLimitWarning = true;
                UpdateModeUi();
            }

            if (!_nearLimitToastShown)
            {
                _nearLimitToastShown = true;
                Toast.MakeText(
                    this,
                    Localization.Current.CameraRecordingNearLimitToast(remainingMiB, remainingSeconds),
                    ToastLength.Long)?.Show();
            }
        }
        else if (_statusText is not null)
        {
            _statusText.Text = Localization.Current.CameraRecordingStatus(elapsedSeconds);
            _statusText.Visibility = ViewStates.Visible;
        }

        _recordingTimerHandler?.PostDelayed(new RunnableAction(UpdateRecordingTimer), 500);
    }

    private long TryGetRecordingBytes()
    {
        var path = _tempVideoPath;
        if (string.IsNullOrEmpty(path))
        {
            return 0;
        }

        try
        {
            return File.Exists(path) ? new FileInfo(path).Length : 0;
        }
        catch
        {
            return 0;
        }
    }

    private void StopRecordingTimer()
    {
        var handler = _recordingTimerHandler;
        _recordingTimerHandler = null;
        handler?.RemoveCallbacksAndMessages(null);
    }

    private void BeginPendingVideoCleanupTracking()
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var previous = Interlocked.Exchange(ref _pendingVideoCleanup, tcs);
        previous?.TrySetResult(true);
    }

    private void CompletePendingVideoCleanup(TaskCompletionSource<bool>? tcs)
    {
        tcs?.TrySetResult(true);
        if (tcs is not null)
        {
            Interlocked.CompareExchange(ref _pendingVideoCleanup, null, tcs);
        }

        if (_destroyed && Volatile.Read(ref _pendingVideoCleanup) is null)
        {
            Interlocked.CompareExchange(ref _current, null, this);
        }
    }

    private void ScheduleVideoFileCleanup(string path)
    {
        var tcs = Volatile.Read(ref _pendingVideoCleanup);
        Task.Run(() =>
        {
            try
            {
                AndroidVideoTempCleanup.OverwriteAndDeleteFile(path);
            }
            finally
            {
                CompletePendingVideoCleanup(tcs);
            }
        });
    }

    private void ForceCloseAndCleanupRecording()
    {
        var recording = _recording;
        _recording = null;
        if (recording is not null)
        {
            try
            {
                recording.Close();
            }
            catch
            {
                // Best-effort close before cleanup.
            }
        }

        var path = _tempVideoPath;
        _tempVideoPath = null;
        _recordingInProgress = false;
        _stoppingRecording = false;
        _capturing = false;
        _finalizing = false;
        _discardRecording = false;
        _confirmedShardSlots.Clear();
        _pendingMaxSlots = 0;
        if (!string.IsNullOrEmpty(path))
        {
            ScheduleVideoFileCleanup(path);
        }
        else
        {
            CompletePendingVideoCleanup(Volatile.Read(ref _pendingVideoCleanup));
        }
    }

    private void ScheduleDestroyCleanupFallback(string capturedPath)
    {
        var handler = new Handler(Looper.MainLooper!);
        handler.PostDelayed(
            () =>
            {
                if (!string.Equals(_tempVideoPath, capturedPath, StringComparison.Ordinal))
                {
                    return;
                }

                // Finalize never arrived; stop waiting and force best-effort cleanup.
                ForceCloseAndCleanupRecording();
            },
            2000);
    }

    /// <summary>
    /// Called by Danger Mode stress exit before the process is killed. Stops
    /// any active recording and returns a task that completes only after the
    /// plaintext temp file has been overwritten/deleted (or cleanup attempted).
    /// </summary>
    internal Task EmergencyCleanupAsync()
    {
        var tcs = Volatile.Read(ref _pendingVideoCleanup);
        if (_recordingInProgress && _recording is not null)
        {
            _discardRecording = true;
            if (!_stoppingRecording)
            {
                _stoppingRecording = true;
                try
                {
                    _recording.Stop();
                }
                catch
                {
                    ForceCloseAndCleanupRecording();
                }
            }

            return tcs?.Task ?? Task.CompletedTask;
        }

        if (_recording is not null)
        {
            ForceCloseAndCleanupRecording();
            return tcs?.Task ?? Task.CompletedTask;
        }

        if (!string.IsNullOrEmpty(_tempVideoPath))
        {
            var path = _tempVideoPath;
            _tempVideoPath = null;
            ScheduleVideoFileCleanup(path);
        }

        return tcs?.Task ?? Task.CompletedTask;
    }

    internal static Task EmergencyCleanupPendingVideoAsync()
    {
        var current = Volatile.Read(ref _current);
        return current is null ? Task.CompletedTask : current.EmergencyCleanupAsync();
    }

    private void SecureDialog(global::Android.App.AlertDialog? dialog)
    {
        AndroidScreenshotProtection.ApplyToDialog(dialog);
        AndroidAccessibilityPrivacy.ApplyCurrentPreferenceToDialog(dialog);
        AndroidTapjackingProtection.ApplyCurrentPreferenceToDialog(dialog);
    }

    private int Dp(int value)
        => (int)(value * (Resources?.DisplayMetrics?.Density ?? 1f));

    public override bool DispatchKeyEvent(KeyEvent? e)
    {
        if (e is not null &&
            _blackoutPreview &&
            (e.KeyCode == Keycode.VolumeDown || e.KeyCode == Keycode.VolumeUp))
        {
            if (e.Action == KeyEventActions.Down && e.RepeatCount == 0)
            {
                ToggleControlsVisibility();
            }

            return true;
        }

        return base.DispatchKeyEvent(e);
    }

    public override void OnBackPressed()
    {
        if (_blackoutPreview)
        {
            SetBlackoutPreview(false);
            return;
        }

        if (_navOpen || _navOverlay?.Visibility == ViewStates.Visible)
        {
            CloseNavigationDrawer();
            return;
        }

        base.OnBackPressed();
    }

    protected override void OnDestroy()
    {
        _destroyed = true;
        ApplyWindowBrightness(false);
        StopRecordingTimer();

        var recording = _recording;
        var waitingForFinalize = recording is not null && _recordingInProgress;
        if (waitingForFinalize)
        {
            // Stop and wait for CameraX Finalize instead of deleting while the
            // Recorder still holds the file. Finalize is still handled even
            // after OnDestroy (see OnVideoRecordEvent).
            _discardRecording = true;
            if (!_stoppingRecording)
            {
                _stoppingRecording = true;
                try
                {
                    recording!.Stop();
                }
                catch
                {
                    ForceCloseAndCleanupRecording();
                    waitingForFinalize = false;
                }
            }

            if (waitingForFinalize && !string.IsNullOrEmpty(_tempVideoPath))
            {
                ScheduleDestroyCleanupFallback(_tempVideoPath);
            }
        }
        else if (recording is not null)
        {
            ForceCloseAndCleanupRecording();
        }
        else if (!_finalizing && !string.IsNullOrEmpty(_tempVideoPath))
        {
            var tempPath = _tempVideoPath;
            _tempVideoPath = null;
            ScheduleVideoFileCleanup(tempPath);
        }

        if (!waitingForFinalize)
        {
            _recordingInProgress = false;
            _stoppingRecording = false;
            _overflowPromptVisible = false;
            _discardRecording = false;
            _capturing = false;
            _confirmedShardSlots.Clear();
            ZeroPendingOverflowBytes();
        }

        if (Volatile.Read(ref _pendingVideoCleanup) is null)
        {
            Interlocked.CompareExchange(ref _current, null, this);
        }

        _cameraProvider?.UnbindAll();
        _cameraProvider = null;
        _cameraSelector = null;
        _preview = null;
        _imageCapture = null;
        _videoCapture = null;
        _recorder = null;
        _cameraControl = null;
        if (_previewView is not null)
        {
            _previewView.Touch -= OnPreviewTouch;
        }

        if (_blackoutView is not null)
        {
            _blackoutView.Touch -= OnPreviewTouch;
            _blackoutView = null;
        }

        _blackoutButton = null;
        _controlsButton = null;
        _topPanel = null;
        _bottomPanel = null;
        _bottomScrim = null;

        if (_edgeSwipeView is not null)
        {
            _edgeSwipeView.Touch -= OnEdgeSwipeTouch;
            _edgeSwipeView = null;
        }

        _navOverlay = null;
        _navDrawer = null;
        _navScrim = null;
        _root = null;

        base.OnDestroy();
    }

    private sealed class RunnableAction : Java.Lang.Object, Java.Lang.IRunnable
    {
        private readonly Action _action;

        public RunnableAction(Action action)
        {
            _action = action;
        }

        public void Run() => _action();
    }

    private sealed class EstimateTextWatcher : Java.Lang.Object, global::Android.Text.ITextWatcher
    {
        private readonly Action<string> _onChanged;

        public EstimateTextWatcher(Action<string> onChanged)
        {
            _onChanged = onChanged;
        }

        public void AfterTextChanged(global::Android.Text.IEditable? s)
            => _onChanged(s?.ToString() ?? string.Empty);

        public void BeforeTextChanged(Java.Lang.ICharSequence? s, int start, int count, int after)
        {
        }

        public void OnTextChanged(Java.Lang.ICharSequence? s, int start, int before, int count)
        {
        }
    }

    private sealed class RecordingEventConsumer : Java.Lang.Object, IConsumer
    {
        private readonly Action<Java.Lang.Object?> _onEvent;

        public RecordingEventConsumer(Action<Java.Lang.Object?> onEvent)
        {
            _onEvent = onEvent;
        }

        public void Accept(Java.Lang.Object? value) => _onEvent(value);
    }

    private sealed class CaptureCallback : ImageCapture.OnImageCapturedCallback
    {
        private readonly Action<byte[]> _onCaptured;
        private readonly Action<Exception> _onError;

        public CaptureCallback(Action<byte[]> onCaptured, Action<Exception> onError)
        {
            _onCaptured = onCaptured;
            _onError = onError;
        }

        public override void OnCaptureSuccess(IImageProxy? image)
        {
            if (image is null)
            {
                _onError(new InvalidOperationException("Camera returned no image."));
                return;
            }

            try
            {
                var plane = image.GetPlanes()?.FirstOrDefault();
                var buffer = plane?.Buffer;
                if (buffer is null)
                {
                    _onError(new InvalidOperationException("Camera returned no image buffer."));
                    return;
                }

                var bytes = new byte[buffer.Remaining()];
                buffer.Get(bytes);
                _onCaptured(bytes);
            }
            catch (Exception ex)
            {
                _onError(ex);
            }
            finally
            {
                image.Close();
            }
        }

        public override void OnError(ImageCaptureException? exception)
        {
            if (exception is null)
            {
                _onError(new InvalidOperationException("Unknown camera error."));
                return;
            }

            _onError(exception);
        }
    }
}

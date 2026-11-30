using Android.Views;
using Android.Widget;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Text;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using System.Linq;
using MobileButton = global::Android.Widget.Button;
using MobileCheckBox = global::Android.Widget.CheckBox;
using MobileColor = global::Android.Graphics.Color;
using FilePath = global::System.IO.Path;

namespace Intersect.Client.Core;

/// <summary>
/// KABRA Android-native, responsive, readable interface. The Intersect game
/// continues to handle authentication, networking, characters and gameplay.
/// This layer is a visual/input frontend only, not a second game client.
/// </summary>
public static partial class AndroidBridge
{
    private static AndroidGameActivity? _nativeActivity;
    private static FrameLayout? _nativeMenuLayer;
    private static FrameLayout? _nativeGameLayer;
    private static LinearLayout? _nativeForm;
    private static LinearLayout? _nativeMenuColumns;
    private static LinearLayout? _nativeRoster;
    private static TextView? _nativeFeedback;
    private static EditText? _nativeUser;
    private static EditText? _nativePassword;
    private static EditText? _nativeEmail;
    private static EditText? _nativePasswordAgain;
    private static MobileCheckBox? _nativeRemember;
    private static EditText? _nativeCharacterName;
    private static Spinner? _nativeClassSpinner;
    private static RadioGroup? _nativeGenderGroup;
    private static string[] _nativeClasses = Array.Empty<string>();
    private static (int Index, string Name, int Level, string Class, string Face)[] _nativeCharacters =
        Array.Empty<(int, string, int, string, string)>();
    private static int _nativeSelectedSlot = -1;
    private static string _nativePage = "login";
    private static bool _nativeControlsEnabled = true;

    private static GradientDrawable NativeBackground(AndroidGameActivity activity, bool primary = false)
    {
        var drawable = new GradientDrawable();
        drawable.SetColor(primary ? MobileColor.Rgb(152, 53, 60) : MobileColor.Argb(229, 18, 23, 39));
        drawable.SetCornerRadius(Dp(activity, 12));
        drawable.SetStroke(Dp(activity, 1), primary
            ? MobileColor.Rgb(227, 159, 113)
            : MobileColor.Argb(185, 176, 134, 95));
        return drawable;
    }

    private static TextView NativeText(AndroidGameActivity activity, string text, int size,
        MobileColor? color = null, bool bold = false)
    {
        var label = new TextView(activity)
        {
            Text = text,
            TextSize = size,
            Gravity = GravityFlags.CenterVertical
        };
        label.SetTextColor(color ?? MobileColor.Rgb(238, 230, 218));
        if (bold) label.Typeface = Typeface.DefaultBold;
        return label;
    }

    private static MobileButton NativeButton(AndroidGameActivity activity, string text, bool primary = false)
    {
        var button = new MobileButton(activity)
        {
            Text = text,
            TextSize = 12
        };
        button.SetAllCaps(false);
        button.SetTextColor(MobileColor.White);
        button.Background = NativeBackground(activity, primary);
        button.SetPadding(Dp(activity, 7), 0, Dp(activity, 7), 0);
        button.SetMinHeight(0);
        return button;
    }

    private static EditText NativeField(AndroidGameActivity activity, string hint,
        bool password = false, bool email = false)
    {
        var field = new EditText(activity)
        {
            Hint = hint,
            TextSize = 13,
            InputType = password
                ? InputTypes.ClassText | InputTypes.TextVariationPassword
                : email ? InputTypes.ClassText | InputTypes.TextVariationEmailAddress
                        : InputTypes.ClassText
        };
        field.SetSingleLine(true);
        field.SetHintTextColor(MobileColor.Rgb(166, 164, 169));
        field.SetTextColor(MobileColor.White);
        field.Background = NativeBackground(activity);
        field.SetPadding(Dp(activity, 10), 0, Dp(activity, 10), 0);
        return field;
    }

    private static void NativeAddField(AndroidGameActivity activity, LinearLayout parent, EditText field)
    {
        var lp = new LinearLayout.LayoutParams(-1, Dp(activity, 35));
        lp.BottomMargin = Dp(activity, 5);
        parent.AddView(field, lp);
    }

    private static void NativeAddAction(AndroidGameActivity activity, LinearLayout parent, MobileButton button)
    {
        var lp = new LinearLayout.LayoutParams(-1, Dp(activity, 34));
        lp.BottomMargin = Dp(activity, 4);
        parent.AddView(button, lp);
    }

    private static void InstallNativeKabraUi(AndroidGameActivity activity, FrameLayout frame)
    {
        _nativeActivity = activity;

        var menu = new FrameLayout(activity);
        menu.SetBackgroundColor(MobileColor.Rgb(11, 16, 29));
        // Original Kabra fantasy landscape behind translucent native panels.
        try
        {
            var backdropPath = FilePath.Combine(Environment.CurrentDirectory,
                "resources", "gui", "kabra_valle.png");
            if (File.Exists(backdropPath))
            {
                var backdropBitmap = BitmapFactory.DecodeFile(backdropPath);
                if (backdropBitmap != null)
                {
                    var backdrop = new ImageView(activity);
                    backdrop.SetImageBitmap(backdropBitmap);
                    backdrop.SetScaleType(ImageView.ScaleType.CenterCrop);
                    menu.AddView(backdrop, new FrameLayout.LayoutParams(-1, -1));
                    var shade = new View(activity);
                    shade.SetBackgroundColor(MobileColor.Argb(151, 8, 11, 25));
                    menu.AddView(shade, new FrameLayout.LayoutParams(-1, -1));
                }
            }
        }
        catch (Exception ex) { Report("NATIVE_BACKGROUND_FALLBACK: " + ex.GetType().Name); }
        var main = new LinearLayout(activity)
        {
            Orientation = Orientation.Vertical,
            FocusableInTouchMode = true
        };
        main.SetPadding(Dp(activity, 9), Dp(activity, 5),
            Dp(activity, 9), Dp(activity, 5));

        // Original project branding, when available, without relying on GWEN fonts.
        var header = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        header.SetGravity(GravityFlags.CenterVertical);
        var logoPath = FilePath.Combine(Environment.CurrentDirectory, "resources", "gui", "kabra_marca.png");
        if (File.Exists(logoPath))
        {
            try
            {
                var bitmap = BitmapFactory.DecodeFile(logoPath);
                if (bitmap != null)
                {
                    var logo = new ImageView(activity);
                    logo.SetImageBitmap(bitmap);
                    logo.SetScaleType(ImageView.ScaleType.FitCenter);
                    header.AddView(logo, new LinearLayout.LayoutParams(Dp(activity, 139), Dp(activity, 42)));
                }
            }
            catch (Exception ex) { Report("NATIVE_LOGO_FALLBACK: " + ex.GetType().Name); }
        }
        var title = NativeText(activity, "KABRA  ·  ANDROID", 16,
            MobileColor.Rgb(241, 195, 136), true);
        header.AddView(title, new LinearLayout.LayoutParams(0, Dp(activity, 43), 1f));
        main.AddView(header, new LinearLayout.LayoutParams(-1, Dp(activity, 45)));

        var columns = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        _nativeMenuColumns = columns;
        var left = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        left.Background = NativeBackground(activity);
        left.SetPadding(Dp(activity, 11), Dp(activity, 5),
            Dp(activity, 11), Dp(activity, 5));
        var leftHeading = NativeText(activity, "TU AVENTURA COMIENZA ACÁ", 13,
            MobileColor.Rgb(243, 203, 160), true);
        left.AddView(leftHeading, new LinearLayout.LayoutParams(-1, Dp(activity, 24)));
        var formScroll = new ScrollView(activity);
        formScroll.FillViewport = false;
        formScroll.VerticalScrollBarEnabled = false;
        _nativeForm = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        _nativeForm.SetPadding(0, Dp(activity, 2), 0, 0);
        formScroll.AddView(_nativeForm);
        left.AddView(formScroll, new LinearLayout.LayoutParams(-1, 0, 1f));

        var spacer = new Space(activity);
        var right = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        right.Background = NativeBackground(activity);
        right.SetPadding(Dp(activity, 10), Dp(activity, 7),
            Dp(activity, 10), Dp(activity, 6));
        right.AddView(NativeText(activity, "NOTICIAS DEL REINO", 15,
            MobileColor.Rgb(242, 206, 160), true), new LinearLayout.LayoutParams(-1, Dp(activity, 28)));
        right.AddView(NativeText(activity, "Kabra Online 2D  ·  Comunidad",
            11, MobileColor.Rgb(204, 204, 213)),
            new LinearLayout.LayoutParams(-1, Dp(activity, 18)));
        var newsText = "Bienvenido al mundo de Kabra.\n\n" +
                       "Iniciá sesión para continuar tu aventura, " +
                       "conocer a otros jugadores y explorar el reino.";
        var newsPath = FilePath.Combine(Environment.CurrentDirectory, "resources", "kabra_novedades.txt");
        try
        {
            if (File.Exists(newsPath))
            {
                var news = File.ReadAllText(newsPath).Trim();
                if (news.Length is > 5 and < 1800) newsText = news;
            }
        }
        catch (Exception ex) { Report("NATIVE_NEWS_FALLBACK: " + ex.GetType().Name); }
        var newsScroller = new ScrollView(activity)
        {
            VerticalScrollBarEnabled = false
        };
        var newsLabel = NativeText(activity, newsText, 12, MobileColor.Rgb(224, 215, 209));
        newsLabel.Gravity = GravityFlags.Top;
        newsLabel.SetPadding(Dp(activity, 5), Dp(activity, 10),
            Dp(activity, 5), Dp(activity, 6));
        newsScroller.AddView(newsLabel);
        right.AddView(newsScroller, new LinearLayout.LayoutParams(-1, 0, 1f));
        var utilityBar = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        var options = NativeButton(activity, "CONFIGURACIÓN");
        options.Click += (_, _) =>
        {
            var dialog = new global::Android.App.AlertDialog.Builder(activity);
            dialog.SetTitle("Controles Android");
            dialog.SetMessage("Controles táctiles en pantalla, movimiento a la izquierda " +
                "y acciones a la derecha. También podés tocar directamente el mundo.");
            dialog.SetPositiveButton("Mostrar", (_, _) =>
            {
                _nativeControlsEnabled = true;
                UpdateNativeKabraUi(false);
            });
            dialog.SetNeutralButton("Ocultar", (_, _) =>
            {
                _nativeControlsEnabled = false;
            });
            dialog.SetNegativeButton("Cerrar", (_, _) => { });
            dialog.Show();
        };
        utilityBar.AddView(options, new LinearLayout.LayoutParams(0, Dp(activity, 30), 1f));
        var exit = NativeButton(activity, "SALIR");
        exit.Click += (_, _) =>
        {
            var dialog = new global::Android.App.AlertDialog.Builder(activity);
            dialog.SetTitle("Salir de Kabra Online");
            dialog.SetMessage("¿Querés cerrar el juego?");
            dialog.SetPositiveButton("Salir", (_, _) => activity.Finish());
            dialog.SetNegativeButton("Seguir jugando", (_, _) => { });
            dialog.Show();
        };
        var exitParams = new LinearLayout.LayoutParams(0, Dp(activity, 30), .45f);
        exitParams.LeftMargin = Dp(activity, 5);
        utilityBar.AddView(exit, exitParams);
        right.AddView(utilityBar, new LinearLayout.LayoutParams(-1, Dp(activity, 30)));

        columns.AddView(left, new LinearLayout.LayoutParams(0, -1, 1.05f));
        columns.AddView(spacer, new LinearLayout.LayoutParams(Dp(activity, 7), 1));
        columns.AddView(right, new LinearLayout.LayoutParams(0, -1, 0.95f));
        main.AddView(columns, new LinearLayout.LayoutParams(-1, 0, 1f));
        _nativeRoster = new LinearLayout(activity) { Orientation = Orientation.Vertical, Visibility = ViewStates.Gone };
        main.AddView(_nativeRoster, new LinearLayout.LayoutParams(-1, 0, 1f));

        var footer = NativeText(activity,
            "KABRA ONLINE  •  MÓVIL  |  Usá los controles táctiles dentro del juego",
            10, MobileColor.Rgb(176, 179, 194));
        main.AddView(footer, new LinearLayout.LayoutParams(-1, Dp(activity, 21)));
        menu.AddView(main, new FrameLayout.LayoutParams(-1, -1));
        frame.AddView(menu, new FrameLayout.LayoutParams(-1, -1));
        _nativeMenuLayer = menu;

        // Floating controls: only the buttons receive touches, the center stays free.
        _nativeGameLayer = CreateKabraTouchHud(activity);
        frame.AddView(_nativeGameLayer, new FrameLayout.LayoutParams(-1, -1));
        _nativeGameLayer.Visibility = ViewStates.Gone;
        NativeBuildForm();
        main.RequestFocus();
        Report("KABRA_NATIVE_ADAPTIVE_UI_READY");
    }

    public static void NativeNotify(string status) => NativeStatus(status);

    private static string HideConnectionDetails(string message)
    {
        const string replacement = "[servidor]";
        message = message.Replace("523.ddns.net", replacement, StringComparison.OrdinalIgnoreCase);
        message = System.Text.RegularExpressions.Regex.Replace(message,
            @"(?<![\w:.])(?:\d{1,3}\.){3}\d{1,3}(?::\d{1,5})?(?![\w.])", replacement);
        message = System.Text.RegularExpressions.Regex.Replace(message,
            @"(?<![\w:])(?:[0-9a-fA-F]{0,4}:){2,}[0-9a-fA-F:.%]+", replacement);
        return System.Text.RegularExpressions.Regex.Replace(message, @"\b(?:55400|55410|38812)\b", replacement);
    }

    public static void NativeAlert(string message, string? title = null)
    {
        var activity = _nativeActivity;
        if (activity == null) return;
        activity.RunOnUiThread(() =>
        {
            try
            {
                NativeStatus(message);
                var dialog = new global::Android.App.AlertDialog.Builder(activity);
                dialog.SetTitle(string.IsNullOrWhiteSpace(title) ? "Kabra Online" : HideConnectionDetails(title));
                dialog.SetMessage(HideConnectionDetails(message));
                dialog.SetPositiveButton("ENTENDIDO", (_, _) => { });
                dialog.Show();
            }
            catch (Exception ex) { Report("NATIVE_ALERT_FAILED: " + ex.GetType().Name); }
        });
    }

    private static void NativeStatus(string status)
    {
        var activity = _nativeActivity;
        if (activity == null) return;
        activity.RunOnUiThread(() =>
        {
            if (_nativeFeedback != null) _nativeFeedback.Text = HideConnectionDetails(status);
        });
    }

    public static void NativeShowLogin()
    {
        var activity = _nativeActivity;
        if (activity == null) return;
        activity.RunOnUiThread(() =>
        {
            if (_nativePage == "login") return;
            _nativePage = "login";
            NativeBuildForm();
        });
    }

    public static void NativeShowCharacters((int index, string name, int level, string className, string face)[] characters)
    {
        var activity = _nativeActivity;
        if (activity == null) return;
        activity.RunOnUiThread(() =>
        {
            _nativeCharacters = characters.Select(c => (c.index, c.name, c.level, c.className, c.face)).ToArray();
            if (!_nativeCharacters.Any(c => c.Index == _nativeSelectedSlot && !string.IsNullOrWhiteSpace(c.Name)))
                _nativeSelectedSlot = Array.FindIndex(_nativeCharacters, c => !string.IsNullOrWhiteSpace(c.Name));
            _nativePage = "characters";
            NativeBuildForm();
        });
    }

    public static void NativeShowCreation(string[] classNames)
    {
        var activity = _nativeActivity;
        if (activity == null) return;
        _nativeClasses = classNames;
        activity.RunOnUiThread(() =>
        {
            _nativePage = "create";
            NativeBuildForm();
        });
    }

    private static void NativeBuildForm()
    {
        var activity = _nativeActivity;
        var panel = _nativeForm;
        if (activity == null || panel == null || _nativeRoster == null || _nativeMenuColumns == null) return;
        var showRoster = _nativePage == "characters";
        _nativeMenuColumns.Visibility = showRoster ? ViewStates.Gone : ViewStates.Visible;
        _nativeRoster.Visibility = showRoster ? ViewStates.Visible : ViewStates.Gone;
        if (showRoster) panel = _nativeRoster;
        panel.RemoveAllViews();
        _nativeFeedback = null;
        _nativeUser = null;
        _nativePassword = null;
        _nativeEmail = null;
        _nativePasswordAgain = null;
        _nativeRemember = null;
        _nativeCharacterName = null;
        _nativeClassSpinner = null;
        _nativeGenderGroup = null;

        if (_nativePage == "login") NativeBuildLogin(activity, panel);
        else if (_nativePage == "register") NativeBuildRegister(activity, panel);
        else if (_nativePage == "characters") NativeBuildCharacters(activity, panel);
        else if (_nativePage == "create") NativeBuildCreator(activity, panel);

        _nativeFeedback = NativeText(activity, "", 11, MobileColor.Rgb(237, 187, 153));
        _nativeFeedback.SetPadding(Dp(activity, 1), Dp(activity, 3), 0, 0);
        panel.AddView(_nativeFeedback, new LinearLayout.LayoutParams(-1, -2));
    }

    private static void NativeBuildLogin(AndroidGameActivity activity, LinearLayout panel)
    {
        _nativeUser = NativeField(activity, "Usuario");
        NativeAddField(activity, panel, _nativeUser);
        _nativePassword = NativeField(activity, "Contraseña", password: true);
        NativeAddField(activity, panel, _nativePassword);

        var actions = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        var submit = NativeButton(activity, "ENTRAR AL MUNDO", true);
        submit.Click += (_, _) =>
        {
            var user = _nativeUser?.Text?.Trim() ?? "";
            var password = _nativePassword?.Text ?? "";
            if (user.Length < 3 || password.Length < 3)
            {
                NativeStatus("Completá usuario y contraseña.");
                return;
            }
            NativeStatus("Conectando con el servidor...");
            var save = _nativeRemember?.Checked == true;
            GameInputQueue.Enqueue(() =>
                Intersect.Client.Interface.Interface.MenuUi?.MainMenu?.AndroidNativeLogin(user, password, save));
        };
        actions.AddView(submit, new LinearLayout.LayoutParams(0, Dp(activity, 37), 1.3f));
        var register = NativeButton(activity, "CREAR CUENTA");
        register.Click += (_, _) =>
        {
            _nativePage = "register";
            NativeBuildForm();
        };
        var regParams = new LinearLayout.LayoutParams(0, Dp(activity, 37), 0.9f);
        regParams.LeftMargin = Dp(activity, 6);
        actions.AddView(register, regParams);
        panel.AddView(actions, new LinearLayout.LayoutParams(-1, Dp(activity, 39)));

        _nativeRemember = new MobileCheckBox(activity) { Text = "Recordar mi sesión", TextSize = 11 };
        _nativeRemember.SetTextColor(MobileColor.Rgb(219, 214, 206));
        panel.AddView(_nativeRemember, new LinearLayout.LayoutParams(-1, Dp(activity, 32)));
    }

    private static void NativeBuildRegister(AndroidGameActivity activity, LinearLayout panel)
    {
        _nativeUser = NativeField(activity, "Nombre de usuario");
        NativeAddField(activity, panel, _nativeUser);
        _nativeEmail = NativeField(activity, "Correo electrónico", email: true);
        NativeAddField(activity, panel, _nativeEmail);
        _nativePassword = NativeField(activity, "Contraseña", password: true);
        NativeAddField(activity, panel, _nativePassword);
        _nativePasswordAgain = NativeField(activity, "Repetir contraseña", password: true);
        NativeAddField(activity, panel, _nativePasswordAgain);
        var send = NativeButton(activity, "CREAR CUENTA", true);
        send.Click += (_, _) =>
        {
            var user = _nativeUser?.Text?.Trim() ?? "";
            var email = _nativeEmail?.Text?.Trim() ?? "";
            var password = _nativePassword?.Text ?? "";
            if (user.Length < 3 || email.Length < 5 || password.Length < 3)
            {
                NativeStatus("Completá todos los datos.");
                return;
            }
            if (password != (_nativePasswordAgain?.Text ?? ""))
            {
                NativeStatus("Las contraseñas no coinciden.");
                return;
            }
            NativeStatus("Enviando registro al servidor...");
            GameInputQueue.Enqueue(() =>
                Intersect.Client.Interface.Interface.MenuUi?.MainMenu?.AndroidNativeRegister(user, email, password));
        };
        NativeAddAction(activity, panel, send);
        var back = NativeButton(activity, "VOLVER AL ACCESO");
        back.Click += (_, _) => { _nativePage = "login"; NativeBuildForm(); };
        NativeAddAction(activity, panel, back);
    }

    private static void NativeBuildCharacters(AndroidGameActivity activity, LinearLayout panel)
    {
        var title = NativeText(activity, "Elegí tu personaje", 19, MobileColor.Rgb(248, 219, 171), true);
        title.Gravity = GravityFlags.Center;
        panel.AddView(title, new LinearLayout.LayoutParams(-1, Dp(activity, 33)));

        var rail = new HorizontalScrollView(activity) { FillViewport = true };
        var slots = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        slots.SetGravity(GravityFlags.Center);
        foreach (var slot in _nativeCharacters)
        {
            var empty = string.IsNullOrWhiteSpace(slot.Name);
            var card = NativeButton(activity, empty ? "＋  Vacío" : slot.Name, slot.Index == _nativeSelectedSlot);
            card.Click += (_, _) =>
            {
                if (empty) { NativeCreateFromRoster(); return; }
                _nativeSelectedSlot = slot.Index;
                NativeBuildForm();
            };
            var size = new LinearLayout.LayoutParams(Dp(activity, 126), Dp(activity, 42)) { RightMargin = Dp(activity, 6) };
            slots.AddView(card, size);
        }
        rail.AddView(slots);
        panel.AddView(rail, new LinearLayout.LayoutParams(-1, Dp(activity, 47)));

        var selected = _nativeCharacters.FirstOrDefault(c => c.Index == _nativeSelectedSlot);
        var hasCharacter = !string.IsNullOrWhiteSpace(selected.Name);
        var showcase = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        showcase.SetGravity(GravityFlags.Center);
        showcase.SetPadding(Dp(activity, 18), Dp(activity, 7), Dp(activity, 18), Dp(activity, 7));
        showcase.Background = NativeBackground(activity);
        var stats = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        var face = hasCharacter && !string.IsNullOrWhiteSpace(selected.Face) ? MobileBitmap("faces/" + selected.Face) : null;
        if (face != null)
        {
            var portrait = new ImageView(activity);
            portrait.SetImageBitmap(face);
            portrait.SetScaleType(ImageView.ScaleType.FitCenter);
            portrait.SetPadding(0, 0, Dp(activity, 15), 0);
            showcase.AddView(portrait, new LinearLayout.LayoutParams(Dp(activity, 108), -1));
        }
        stats.AddView(NativeText(activity, hasCharacter ? selected.Name : "Todavía no tenés personajes",
            22, MobileColor.Rgb(247, 224, 184), true));
        if (hasCharacter)
            stats.AddView(NativeText(activity, $"{selected.Class}  ·  Nivel {selected.Level}", 14));
        showcase.AddView(stats, new LinearLayout.LayoutParams(-2, -2));
        var previewSize = new LinearLayout.LayoutParams(-1, 0, 1f)
        { LeftMargin = Dp(activity, 16), RightMargin = Dp(activity, 16), BottomMargin = Dp(activity, 7) };
        panel.AddView(showcase, previewSize);

        var actions = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        var logout = NativeButton(activity, "Cerrar sesión");
        logout.Click += (_, _) => GameInputQueue.Enqueue(() =>
        {
            Intersect.Client.Core.Main.Logout(false, skipFade: true);
            NativeShowLogin();
        });
        actions.AddView(logout, new LinearLayout.LayoutParams(0, Dp(activity, 42), 1f));
        var create = NativeButton(activity, "Crear personaje", !hasCharacter);
        create.Enabled = _nativeCharacters.Length == 0 || _nativeCharacters.Any(c => string.IsNullOrWhiteSpace(c.Name));
        create.Click += (_, _) => NativeCreateFromRoster();
        actions.AddView(create, new LinearLayout.LayoutParams(0, Dp(activity, 42), 1f));
        var play = NativeButton(activity, "Entrar al mundo", true);
        play.Enabled = hasCharacter;
        play.Click += (_, _) =>
        {
            NativeStatus("Entrando con " + selected.Name + "…");
            GameInputQueue.Enqueue(() =>
                Intersect.Client.Interface.Interface.MenuUi?.MainMenu?.AndroidPlayCharacter(selected.Index));
        };
        actions.AddView(play, new LinearLayout.LayoutParams(0, Dp(activity, 42), 1.35f));
        panel.AddView(actions);
    }

    private static void NativeCreateFromRoster()
    {
        NativeStatus("Cargando creación de personaje…");
        GameInputQueue.Enqueue(() =>
            Intersect.Client.Interface.Interface.MenuUi?.MainMenu?.AndroidRequestNewCharacter());
    }

    private static void NativeBuildCreator(AndroidGameActivity activity, LinearLayout panel)
    {
        _nativeCharacterName = NativeField(activity, "Nombre de tu personaje");
        NativeAddField(activity, panel, _nativeCharacterName);
        if (_nativeClasses.Length == 0)
        {
            panel.AddView(NativeText(activity,
                "El servidor todavía no cargó las clases disponibles.", 11));
            return;
        }
        var spinner = new Spinner(activity);
        spinner.Background = NativeBackground(activity);
        var adapter = new ArrayAdapter<string>(activity,
            global::Android.Resource.Layout.SimpleSpinnerItem, _nativeClasses);
        adapter.SetDropDownViewResource(global::Android.Resource.Layout.SimpleSpinnerDropDownItem);
        spinner.Adapter = adapter;
        _nativeClassSpinner = spinner;
        panel.AddView(spinner, new LinearLayout.LayoutParams(-1, Dp(activity, 37)));

        var genders = new RadioGroup(activity) { Orientation = Orientation.Horizontal };
        var male = new RadioButton(activity) { Text = "Masculino", TextSize = 12 };
        var female = new RadioButton(activity) { Text = "Femenino", TextSize = 12 };
        male.Id = View.GenerateViewId();
        female.Id = View.GenerateViewId();
        genders.AddView(male);
        genders.AddView(female);
        genders.Check(male.Id);
        _nativeGenderGroup = genders;
        panel.AddView(genders, new LinearLayout.LayoutParams(-1, Dp(activity, 38)));

        var create = NativeButton(activity, "CREAR PERSONAJE", true);
        create.Click += (_, _) =>
        {
            var name = _nativeCharacterName?.Text?.Trim() ?? "";
            var className = _nativeClassSpinner?.SelectedItem?.ToString() ?? "";
            var isFemale = genders.CheckedRadioButtonId == female.Id;
            if (name.Length < 3)
            {
                NativeStatus("Ingresá un nombre válido.");
                return;
            }
            NativeStatus("Creando personaje...");
            GameInputQueue.Enqueue(() =>
                Intersect.Client.Interface.Interface.MenuUi?.MainMenu?.AndroidCreateCharacter(name, className, isFemale));
        };
        NativeAddAction(activity, panel, create);
        var back = NativeButton(activity, "VOLVER A MIS PERSONAJES");
        back.Click += (_, _) =>
        {
            GameInputQueue.Enqueue(() =>
                Intersect.Client.Interface.Interface.MenuUi?.MainMenu?.AndroidReturnToCharacters());
        };
        NativeAddAction(activity, panel, back);
    }

    private static FrameLayout CreateNativeGameHud(AndroidGameActivity activity)
    {
        var layer = new FrameLayout(activity);
        var movement = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        var north = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        north.AddView(new Space(activity),
            new LinearLayout.LayoutParams(Dp(activity, 40), Dp(activity, 40)));
        north.AddView(NativeVirtualKey(activity, "▲", Keys.W),
            new LinearLayout.LayoutParams(Dp(activity, 40), Dp(activity, 40)));
        movement.AddView(north);
        var south = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        foreach (var (text, key) in new[] { ("◀", Keys.A), ("▼", Keys.S), ("▶", Keys.D) })
            south.AddView(NativeVirtualKey(activity, text, key),
                new LinearLayout.LayoutParams(Dp(activity, 40), Dp(activity, 40)));
        movement.AddView(south);
        var movementParams = new FrameLayout.LayoutParams(
            Dp(activity, 120), Dp(activity, 80),
            GravityFlags.Left | GravityFlags.Bottom);
        movementParams.LeftMargin = Dp(activity, 9);
        movementParams.BottomMargin = Dp(activity, 8);
        layer.AddView(movement, movementParams);

        var actions = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        var row1 = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        foreach (var (text, key) in new[] {
            ("ATQ", Keys.E), ("TOMAR", Keys.Space), ("BOL", Keys.I), ("MIS", Keys.L)
        })
            row1.AddView(NativeVirtualKey(activity, text, key),
                new LinearLayout.LayoutParams(Dp(activity, 49), Dp(activity, 38)));
        actions.AddView(row1);
        var row2 = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        foreach (var (text, key) in new[] {
            ("1", Keys.D1), ("2", Keys.D2), ("3", Keys.D3)
        })
            row2.AddView(NativeVirtualKey(activity, text, key),
                new LinearLayout.LayoutParams(Dp(activity, 37), Dp(activity, 38)));
        var chat = NativeButton(activity, "CHAT");
        chat.Click += (_, _) => OpenNativeKeyboard(
            "Chat de Kabra", "", false, 255,
            value =>
            {
                if (!string.IsNullOrWhiteSpace(value))
                    Intersect.Client.Interface.Interface.GameUi?.SubmitAndroidChat(value);
            });
        row2.AddView(chat, new LinearLayout.LayoutParams(Dp(activity, 83), Dp(activity, 38)));
        actions.AddView(row2);
        var actionsParams = new FrameLayout.LayoutParams(
            Dp(activity, 196), Dp(activity, 80),
            GravityFlags.Right | GravityFlags.Bottom);
        actionsParams.RightMargin = Dp(activity, 10);
        actionsParams.BottomMargin = Dp(activity, 8);
        layer.AddView(actions, actionsParams);
        return layer;
    }

    private static MobileButton NativeVirtualKey(AndroidGameActivity activity,
        string label, Keys key)
    {
        var button = NativeButton(activity, label);
        button.TextSize = 11;
        button.Alpha = .83f;
        button.Touch += (_, e) =>
        {
            if (e.Event == null) return;
            switch (e.Event.ActionMasked)
            {
                case MotionEventActions.Down:
                case MotionEventActions.PointerDown:
                    Intersect.Client.MonoGame.Input.AndroidTouchInput.SetVirtualKey(key, true);
                    break;
                case MotionEventActions.Up:
                case MotionEventActions.PointerUp:
                case MotionEventActions.Cancel:
                    Intersect.Client.MonoGame.Input.AndroidTouchInput.SetVirtualKey(key, false);
                    break;
            }
            e.Handled = true;
        };
        return button;
    }

    private static void UpdateNativeKabraUi(bool inGame)
    {
        var activity = _nativeActivity;
        if (activity == null) return;
        activity.RunOnUiThread(() =>
        {
            if (_nativeMenuLayer != null)
                _nativeMenuLayer.Visibility = inGame ? ViewStates.Gone : ViewStates.Visible;
            if (_nativeGameLayer != null)
                _nativeGameLayer.Visibility = inGame && _nativeControlsEnabled ? ViewStates.Visible : ViewStates.Gone;
        });
    }

    private static void StopNativeKabraUi()
    {
        StopKabraMobileHud();
        _nativeActivity = null;
        _nativeMenuLayer = null;
        _nativeGameLayer = null;
        _nativeForm = null;
        _nativeMenuColumns = null;
        _nativeRoster = null;
        _nativeCharacters = Array.Empty<(int, string, int, string, string)>();
        _nativeSelectedSlot = -1;
        _nativeFeedback = null;
        _nativeUser = null;
        _nativePassword = null;
        _nativeEmail = null;
        _nativePasswordAgain = null;
        _nativeRemember = null;
        _nativeCharacterName = null;
        _nativeClassSpinner = null;
        _nativeGenderGroup = null;
        _nativePage = "login";
    }
}


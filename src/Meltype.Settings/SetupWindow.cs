// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using Meltype.Setup;
using Path = Avalonia.Controls.Shapes.Path;

namespace Meltype.SettingsApp;

/// <summary>
/// インストールとアンインストールの画面 (Windows)。setup.exe・uninstall.exe が、この設定アプリを一時フォルダーに置いて
/// --setup &lt;setup.exe&gt; &lt;setup.exe の引数&gt; で起動する (引数に /UNINSTALL があればアンインストール)。
/// 入れる・外す処理は Meltype.Setup.Core の <see cref="Installer"/>・<see cref="Uninstaller"/> (画面を出さない /VERYSILENT と同じ)。
/// 画面は 3 つ: 始める前 (入るもの・消すものと、選ぶもの) → 手順の一覧に印を付けながら進める → 結果 (手順の一覧をそのまま残す)。
/// /SILENT は進めている間だけを出す。終了コードは setup.exe の終了コードになる (0: 終えた・1: 失敗した・2: 取りやめた)。
/// 見た目は公式サイトに合わせる (丸ゴシックの Zen Maru Gothic・水色とピンク・角の丸いカード)。
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class SetupWindow : Window
{
    private readonly string _setup;
    private readonly SetupOptions _options;
    // アンインストールでは null
    private readonly PayloadInfo? _info;
    private readonly string? _installed = Installer.InstalledVersion();
    private readonly bool _imeInUse;
    private readonly ContentControl _body = new();
    private readonly StackPanel _buttons = new() { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
    private readonly Control _license;
    private readonly Border _footer;
    private bool _working;
    private bool _finishing;
    private int _exitCode = 2;

    private IReadOnlyList<string> Steps => _options.Uninstall ? Uninstaller.Steps : Installer.Steps;

    private SetupWindow(string setup, SetupOptions options, PayloadInfo? info)
    {
        _setup = setup;
        _options = options;
        _info = info;
        _imeInUse = info is { HasIme: true } && MeltypeIme.IsInUse();
        Title = options.Uninstall ? "Meltype のアンインストール" : "Meltype のインストール";
        Width = 600;
        Height = 760;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        // フォントは Meltype.Settings.csproj が Windows のビルドにだけ入れる
        FontFamily = new FontFamily("avares://MeltypeSettings/Fonts#Zen Maru Gothic");
        Resources.ThemeDictionaries[ThemeVariant.Light] = Palette(dark: false);
        Resources.ThemeDictionaries[ThemeVariant.Dark] = Palette(dark: true);
        // ボタンはサイトと同じ、丸い端の太字
        Styles.Add(new Style(x => x.OfType<Button>())
        {
            Setters =
            {
                new Setter(CornerRadiusProperty, new CornerRadius(18)),
                new Setter(MinWidthProperty, 108.0),
                new Setter(MinHeightProperty, 36.0),
                new Setter(HorizontalContentAlignmentProperty, HorizontalAlignment.Center),
                new Setter(FontWeightProperty, FontWeight.Bold),
            },
        });
        Styles.Add(new Style(x => x.OfType<Canvas>().Class("snowflake"))
        {
            Animations =
            {
                new Animation
                {
                    Duration = TimeSpan.FromSeconds(2.4),
                    IterationCount = IterationCount.Infinite,
                    Children =
                    {
                        new KeyFrame { Cue = new Cue(0), Setters = { new Setter(RotateTransform.AngleProperty, 0.0) } },
                        new KeyFrame { Cue = new Cue(1), Setters = { new Setter(RotateTransform.AngleProperty, 360.0) } },
                    },
                },
            },
        });
        Styles.Add(new Style(x => x.OfType<Border>().Class("card"))
        {
            Setters = { new Setter(Border.CornerRadiusProperty, new CornerRadius(16)), new Setter(Border.PaddingProperty, new Thickness(18, 14)) },
        });

        // GPL は使うための同意を求めないので、同意の画面は出さずに、ライセンスを開けるようにしておく
        var link = new HyperlinkButton { Content = "GNU GPL v3", Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
        link.Click += async (_, _) => await Launcher.LaunchFileInfoAsync(new FileInfo(System.IO.Path.Combine(AppContext.BaseDirectory, "LICENSE.txt")));
        var licenseText = Muted(" のフリーソフトウェアです", 13);
        licenseText.VerticalAlignment = VerticalAlignment.Center;
        _license = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, IsVisible = false, Children = { link, licenseText } };
        var footer = new DockPanel();
        DockPanel.SetDock(_buttons, Dock.Right);
        footer.Children.Add(_buttons);
        footer.Children.Add(_license);
        _footer = new Border { Padding = new Thickness(24, 14), Child = footer };
        Themed(_footer, Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush");
        var root = new DockPanel();
        DockPanel.SetDock(_footer, Dock.Bottom);
        root.Children.Add(_footer);
        root.Children.Add(new ScrollViewer { Content = _body });
        Content = root;
        Themed(this, BackgroundProperty, "SolidBackgroundFillColorBaseBrush");

        // 窓を閉じると、Avalonia は終了コード 0 で終わる。終了コードを渡せるよう、閉じるのは Finish で行う (進めている間は閉じない)
        Closing += (_, e) =>
        {
            if (_finishing) return;
            e.Cancel = true;
            if (!_working) Finish();
        };
        if (options.Mode == SetupMode.Progress) Opened += (_, _) => Run(DefaultChoice(), deleteData: false);
        else if (options.Uninstall) ShowUninstallWelcome();
        else ShowWelcome();
    }

    /// <summary>
    /// 起動の引数が --setup &lt;setup.exe&gt; &lt;setup.exe の引数&gt; なら、窓を作るもの (でなければ null)。
    /// インストールで setup.exe の中身を読めなければ、窓を作るときに例外 (setup.exe が先に確かめているので、ふつうは起きない)。
    /// </summary>
    public static Func<Window>? FromArgs(string[] args) => args is ["--setup", var setup, .. var setupArgs]
        ? () =>
        {
            var options = SetupOptions.Parse(setupArgs);
            if (options.Uninstall) return new SetupWindow(setup, options, null);
            using var payload = Payload.Open(setup) ?? throw new InvalidDataException($"インストーラーの中身がありません: {setup}");
            return new SetupWindow(setup, options, payload.Info);
        }
    : null;

    // 画面を出さないインストール (MeltypeSetup の InstallSilently) と同じ既定
    private InstallChoice DefaultChoice() => new(_options.Ime ?? _installed is null, _options.Startup ?? true);

    private void ShowWelcome()
    {
        var info = _info!;
        var parts = new List<Control>();
        if (_installed is null)
        {
            parts.Add(Heading($"Meltype {info.Version} をインストールします"));
            parts.Add(Muted("ローマ字でいつもどおり打つだけで、日本語と英語を自動で打ち分けます。"));
        }
        else
        {
            parts.Add(Heading(_installed == info.Version ? $"Meltype {info.Version} を入れ直します" : $"Meltype を {info.Version} に更新します"));
            parts.Add(Muted($"今の版は {_installed} です。設定・学習データ・ユーザー辞書は、そのまま使えます。"));
        }
        parts.Add(Contents(info));

        var choice = DefaultChoice();
        ToggleSwitch? ime = null, startup = null;
        var options = new List<Control>();
        if (_imeInUse)
        {
            options.Add(Muted("使っている Meltype IME も新しい版に更新します (管理者の確認が出ます)。"));
        }
        else if (info.HasIme)
        {
            ime = Toggle(choice.Ime);
            options.Add(Row("Meltype IME を登録する",
                "入力欄に直接入力する方式です。登録には管理者の確認が出ます。登録しなければ、変換ボックスで入力する Meltype キーボードで動きます (あとから「動作モード」で登録できます)。",
                ime));
        }
        // 更新では、設定アプリの「Windows の起動時に起動」で選んだものを変えない
        if (_installed is null)
        {
            startup = Toggle(choice.Startup);
            options.Add(Row("Windows の起動時に起動する", "サインインしたら、すぐ打てるようにします。", startup));
        }
        if (options.Count > 0) parts.Add(Card(options));
        Show(parts);

        var install = new Button { Content = _installed is null ? "インストール" : "更新", Classes = { "accent" }, IsDefault = true };
        install.Click += (_, _) => Run(new InstallChoice(ime?.IsChecked ?? choice.Ime, startup?.IsChecked ?? choice.Startup), deleteData: false);
        var cancel = new Button { Content = "キャンセル", IsCancel = true };
        cancel.Click += (_, _) => Finish();
        SetButtons(install, cancel);
        _license.IsVisible = true;
    }

    // 入るもの: フォルダーごとの大きさの帯と一覧、入れる場所
    private static Border Contents(PayloadInfo info)
    {
        var parts = info.Parts.Where(part => part.Size > 0)
            .Select(part => (Known: Array.FindIndex(KnownParts, known => known.Name == part.Name), part.Name, part.Size))
            .OrderBy(part => part.Known < 0 ? KnownParts.Length : part.Known)
            .Select(part => part.Known < 0 ? (Label: part.Name, Color: OtherColor, part.Size) : (KnownParts[part.Known].Label, KnownParts[part.Known].Color, part.Size));
        var bar = new Grid { Height = 10 };
        var rows = new StackPanel { Spacing = 6 };
        foreach (var (label, color, size) in parts)
        {
            bar.ColumnDefinitions.Add(new ColumnDefinition(size, GridUnitType.Star));
            var piece = new Border { Background = new SolidColorBrush(color) };
            Grid.SetColumn(piece, bar.ColumnDefinitions.Count - 1);
            bar.Children.Add(piece);
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 10 };
            var name = new TextBlock { Text = label };
            var amount = Muted(Size(size), 13);
            Grid.SetColumn(name, 1);
            Grid.SetColumn(amount, 2);
            row.Children.Add(new Ellipse { Width = 10, Height = 10, Fill = new SolidColorBrush(color), VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(name);
            row.Children.Add(amount);
            rows.Children.Add(row);
        }
        var header = new DockPanel();
        var total = Muted($"合計 {Size(info.Size)}", 13);
        DockPanel.SetDock(total, Dock.Right);
        header.Children.Add(total);
        header.Children.Add(new TextBlock { Text = "入るもの", FontWeight = FontWeight.Bold });
        var where = new StackPanel
        {
            Spacing = 2,
            Children =
            {
                Muted("入れる場所 (このユーザーだけ。管理者の権限は要りません)", 12),
                new SelectableTextBlock { Text = Installer.AppDirectory, FontSize = 12, TextWrapping = TextWrapping.Wrap },
            },
        };
        return Card([header, new Border { CornerRadius = new CornerRadius(5), ClipToBounds = true, Child = bar }, rows, where]);
    }

    private void ShowUninstallWelcome()
    {
        var app = Installer.AppDirectory;
        var items = new List<(string Label, string? Note)> { ("Meltype の本体と設定アプリ", $"{app} ({Size(DirectorySize(app))})"), ("スタートメニューの「Meltype」", null), ("Windows の起動時の起動", null) };
        if (File.Exists(System.IO.Path.Combine(app, "setup-ime.ps1"))) items.Add(("Meltype IME の登録 (登録していれば。管理者の確認が出ます)", null));
        var rows = new StackPanel { Spacing = 8 };
        rows.Children.Add(new TextBlock { Text = "消すもの", FontWeight = FontWeight.Bold });
        foreach (var (label, note) in items)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 10 };
            var text = new StackPanel { Spacing = 2, Children = { new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap } } };
            if (note is not null) text.Children.Add(Muted(note, 12));
            Grid.SetColumn(text, 1);
            row.Children.Add(new Ellipse { Width = 8, Height = 8, Fill = new SolidColorBrush(Sky), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 7, 0, 0) });
            row.Children.Add(text);
            rows.Children.Add(row);
        }
        var data = Toggle(false);
        Show(
        [
            Heading("Meltype をアンインストールします"),
            Muted("このパソコンから Meltype を取り除きます。"),
            Card([rows]),
            Card([Row("設定・学習データも削除する",
                $"{Installer.DataDirectory} の設定・学習データ・ユーザー辞書を消します。残しておけば、入れ直したときにそのまま使えます。", data)]),
        ]);
        var uninstall = new Button { Content = "アンインストール", Classes = { "accent" } };
        uninstall.Click += (_, _) => Run(DefaultChoice(), deleteData: data.IsChecked == true);
        // 消すほうは取り消せないので、Enter はキャンセルにする
        var cancel = new Button { Content = "キャンセル", IsCancel = true, IsDefault = true };
        cancel.Click += (_, _) => Finish();
        SetButtons(uninstall, cancel);
    }

    private async void Run(InstallChoice choice, bool deleteData)
    {
        var steps = Steps.Select(label => new StepRow(label)).ToList();
        var states = steps.Select(_ => StepState.Pending).ToArray();
        // 進み具合の帯: インストールはほとんどの時間がファイルの展開 (最初の手順) なので、それを重く数える
        var weights = steps.Select((_, index) => !_options.Uninstall && index == 0 ? 8.0 : 1.0).ToArray();
        var running = 0.0;
        var bar = new ProgressBar { Minimum = 0, Maximum = 1, MinHeight = 8, Height = 8, CornerRadius = new CornerRadius(4) };
        AutomationProperties.SetName(bar, "進み具合");
        var detail = Muted("", 12);
        detail.TextWrapping = TextWrapping.NoWrap;
        detail.TextTrimming = TextTrimming.CharacterEllipsis;
        void Update() => bar.Value = (Enumerable.Range(0, states.Length).Sum(i => states[i] switch
        {
            StepState.Pending => 0,
            StepState.Running => weights[i] * running,
            _ => weights[i],
        })) / weights.Sum();

        var verb = _options.Uninstall ? "アンインストール" : _installed is null ? "インストール" : "更新";
        var list = Card(steps.Select(step => step.Control));
        Show([Heading($"{verb}しています…"), list, bar, detail]);
        SetButtons();
        _working = true;
        var log = new SetupLog(_options.Log);
        var report = new SetupReport(log, Steps,
            (index, state) => Dispatcher.UIThread.Post(() =>
            {
                states[index] = state;
                steps[index].Set(state);
                running = 0;
                detail.Text = "";
                Update();
            }),
            (text, fraction) => Dispatcher.UIThread.Post(() =>
            {
                detail.Text = text;
                running = fraction ?? running;
                Update();
            }));
        string? error = null;
        try
        {
            var silent = _options.Mode != SetupMode.Wizard;
            if (_options.Uninstall) await Task.Run(() => Uninstaller.Uninstall(silent, deleteData, log, report));
            else await Task.Run(() => Installer.Install(_setup, choice, silent, log, report));
            _exitCode = 0;
        }
        catch (Exception ex) when (ex is InstallException or IOException or UnauthorizedAccessException)
        {
            error = ex.Message;
            _exitCode = 1;
        }
        finally
        {
            _working = false;
        }

        if (_options.Mode == SetupMode.Progress)
        {
            if (error is null && !_options.Uninstall) StartMeltype(log);
            Finish();
            return;
        }
        // 手順の印は Post で届くので、届き終えてから結果の画面にする
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        ShowResult(verb, list, states, error, log);
    }

    /// <summary>結果の画面。list は進めている間の手順の一覧 (印を付けたまま、この画面に移す)。</summary>
    private void ShowResult(string verb, Border list, StepState[] states, string? error, SetupLog log)
    {
        (list.Parent as Panel)?.Children.Remove(list);
        var parts = new List<Control> { Heading(error is null ? $"{verb}しました" : $"{verb}できませんでした"), list };
        Button button;
        if (error is not null)
        {
            parts.Add(Themed(new SelectableTextBlock { Text = error, TextWrapping = TextWrapping.Wrap }, TextBlock.ForegroundProperty, "MtDanger"));
            parts.Add(new SelectableTextBlock { Text = $"記録: {log.Path}", FontSize = 12, TextWrapping = TextWrapping.Wrap });
            button = new Button { Content = "閉じる", Classes = { "accent" }, IsDefault = true, IsCancel = true };
            button.Click += (_, _) => Finish();
        }
        else if (_options.Uninstall)
        {
            parts.Add(Muted("今まで使ってくださって、ありがとうございました。"));
            button = new Button { Content = "閉じる", Classes = { "accent" }, IsDefault = true, IsCancel = true };
            button.Click += (_, _) => Finish();
        }
        else
        {
            // 手順 1 は IME の登録 (Installer.Steps)。使っていない IME の登録は、失敗しても入れるのは続ける
            if (states[1] == StepState.Failed) parts.Add(Muted("Meltype IME は登録できませんでした。Meltype キーボードで動きます (あとから「動作モード」で登録できます)。"));
            parts.Add(Muted("タスクトレイに Meltype のアイコンが出たら、いつもどおりローマ字で打つだけです。設定・辞書は、スタートメニューの「Meltype」で開けます。"));
            var start = new CheckBox { Content = "Meltype を起動する", IsChecked = true };
            parts.Add(start);
            button = new Button { Content = "完了", Classes = { "accent" }, IsDefault = true };
            button.Click += (_, _) =>
            {
                if (start.IsChecked == true) StartMeltype(log);
                Finish();
            };
        }
        Show(parts);
        SetButtons(button);
    }

    private static void StartMeltype(SetupLog log)
    {
        try
        {
            Installer.StartMeltype();
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            log.Write($"Meltype を起動できませんでした: {ex.Message}");
        }
    }

    /// <summary>上にロゴ、その下に parts を縦に並べる。</summary>
    private void Show(IEnumerable<Control> parts)
    {
        var logo = new Image
        {
            Source = new Bitmap(AssetLoader.Open(new Uri("avares://MeltypeSettings/Assets/logo.png"))),
            Width = 170,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 4),
        };
        var page = new StackPanel { Spacing = 12, Margin = new Thickness(32, 20, 32, 24) };
        page.Children.Add(logo);
        page.Children.AddRange(parts);
        _body.Content = page;
    }

    private void SetButtons(params Button[] buttons)
    {
        _buttons.Children.Clear();
        _buttons.Children.AddRange(buttons);
        _license.IsVisible = false;
        // 進めている間は押せるものが無いので、下の帯ごと隠す
        _footer.IsVisible = buttons.Length > 0;
    }

    private void Finish()
    {
        _finishing = true;
        (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown(_exitCode);
    }

    private static TextBlock Heading(string text) =>
        Themed(new TextBlock { Text = text, FontSize = 22, FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap }, TextBlock.ForegroundProperty, "MtStrong");

    private static TextBlock Muted(string text, double size = 14) =>
        Themed(new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap }, TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");

    /// <summary>property を、ライト / ダークで変わる色 (<see cref="Palette"/> の key) にする。</summary>
    private static T Themed<T>(T control, AvaloniaProperty property, string key) where T : Control
    {
        control.Bind(property, control.GetResourceObservable(key));
        return control;
    }

    private static Border Card(IEnumerable<Control> children)
    {
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.AddRange(children);
        var card = new Border { Classes = { "card" }, BorderThickness = new Thickness(1), Child = panel };
        Themed(card, Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush");
        return Themed(card, Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
    }

    private static ToggleSwitch Toggle(bool value) => new() { OnContent = null, OffContent = null, IsChecked = value, VerticalAlignment = VerticalAlignment.Center };

    private static Grid Row(string title, string description, Control control)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 24 };
        AutomationProperties.SetName(control, title);
        Grid.SetColumn(control, 1);
        grid.Children.Add(new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center, Children = { new TextBlock { Text = title, FontWeight = FontWeight.Bold }, Muted(description, 12) } });
        grid.Children.Add(control);
        return grid;
    }

    private static string Size(long bytes) => bytes switch
    {
        < 1024 * 1024 => $"{bytes / 1024.0:0} KB",
        < 10L * 1024 * 1024 => $"{bytes / 1024.0 / 1024:0.0} MB",
        _ => $"{bytes / 1024.0 / 1024:0} MB",
    };

    private static long DirectorySize(string directory)
    {
        try
        {
            return new DirectoryInfo(directory).EnumerateFiles("*", SearchOption.AllDirectories).Sum(file => file.Length);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    /// <summary>手順の一覧の 1 行: 印と名前。待っている・しない手順は薄く出す。</summary>
    private sealed class StepRow
    {
        private readonly string _name;
        private readonly ContentControl _icon = new() { Width = 20, Height = 20, VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock _label = new() { VerticalAlignment = VerticalAlignment.Center };

        public Control Control { get; }

        public StepRow(string name)
        {
            _name = name;
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 12 };
            Grid.SetColumn(_label, 1);
            grid.Children.Add(_icon);
            grid.Children.Add(_label);
            Control = grid;
            Set(StepState.Pending);
        }

        public void Set(StepState state)
        {
            _label.Opacity = state is StepState.Pending or StepState.Skipped ? 0.55 : 1;
            _label.Text = state == StepState.Skipped ? $"{_name} (しない)" : _name;
            _icon.Content = state switch
            {
                StepState.Running => Snowflake(),
                StepState.Done => Mark(Sky, "M5.5,10.5 L8.5,13.5 L14.5,7"),
                StepState.Failed => Mark(Danger, "M7,7 L13,13 M13,7 L7,13"),
                StepState.Skipped => Outline("M7,10 L13,10"),
                _ => Outline(null),
            };
            var said = state switch { StepState.Running => "実行中", StepState.Done => "完了", StepState.Failed => "失敗", StepState.Skipped => "しない", _ => "待機中" };
            AutomationProperties.SetName(Control, $"{_name}: {said}");
        }

        // 実行中の印: ロゴの雪の結晶 (6 本の枝)。回すのは窓のスタイル (snowflake) で、手順が終わって印を替えれば止まる
        private static Canvas Snowflake()
        {
            var flake = new Canvas { Width = 20, Height = 20, Classes = { "snowflake" }, RenderTransform = new RotateTransform() };
            for (var arm = 0; arm < 6; arm++)
            {
                flake.Children.Add(new Path
                {
                    Data = Geometry.Parse("M10,10 L10,2.5 M7.6,4.3 L10,6.4 L12.4,4.3"),
                    Stroke = new SolidColorBrush(Sky),
                    StrokeThickness = 1.8,
                    StrokeLineCap = PenLineCap.Round,
                    StrokeJoin = PenLineJoin.Round,
                    Width = 20,
                    Height = 20,
                    RenderTransform = new RotateTransform(arm * 60),
                });
            }
            return flake;
        }

        private static Grid Mark(Color color, string path) => new()
        {
            Children =
            {
                new Ellipse { Width = 20, Height = 20, Fill = new SolidColorBrush(color) },
                new Path { Data = Geometry.Parse(path), Stroke = Brushes.White, StrokeThickness = 2.2, StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round },
            },
        };

        private static Grid Outline(string? path)
        {
            var grid = new Grid();
            grid.Children.Add(Themed(new Ellipse { Width = 18, Height = 18, StrokeThickness = 1.5 }, Shape.StrokeProperty, "MtLineStrong"));
            if (path is not null) grid.Children.Add(Themed(new Path { Data = Geometry.Parse(path), StrokeThickness = 1.5, StrokeLineCap = PenLineCap.Round }, Shape.StrokeProperty, "TextFillColorSecondaryBrush"));
            return grid;
        }
    }

    // 色は公式サイト (web/public/assets/css/site.css) と同じ
    private static readonly Color Sky = Color.Parse("#3AAEE8");
    private static readonly Color Danger = Color.Parse("#D9466F");
    private static readonly Color OtherColor = Color.Parse("#A3AEC7");

    // 入るもの: setup.exe の中身のフォルダー (PayloadInfo.Parts) の名前と色。この順に並べる
    private static readonly (string Name, string Label, Color Color)[] KnownParts =
    [
        (Payload.RootPart, "Meltype 本体・設定アプリ", Sky),
        ("tip", "Meltype IME", Color.Parse("#FF8AB4")),
        ("mozc", "かな漢字変換 (Mozc)", Color.Parse("#7391EE")),
        ("zenzai", "AI 変換 (Zenzai)", Color.Parse("#4FD1A5")),
        ("dotnet", ".NET ランタイム", Color.Parse("#F5C451")),
    ];

    /// <summary>
    /// ライト / ダークの色。FluentAvalonia の色のリソースを、この窓の中だけ上書きする (窓の背景・カード・文字・トグル・ボタンなど)。
    /// 押すもの (ボタン・トグル・チェック) はピンク、進み具合と完了の印は水色。
    /// </summary>
    private static ResourceDictionary Palette(bool dark)
    {
        var accent = dark ? "#FF8AB4" : "#CF386F";
        var accentHover = dark ? "#FF9FC3" : "#B92F61";
        var accentPressed = dark ? "#F27AA6" : "#A32955";
        var onAccent = dark ? "#0D1424" : "#FFFFFF";
        var colors = new Dictionary<string, string>
        {
            ["SolidBackgroundFillColorBaseBrush"] = dark ? "#0D1424" : "#F6FBFF",
            ["CardBackgroundFillColorDefaultBrush"] = dark ? "#111A2E" : "#FFFFFF",
            ["CardStrokeColorDefaultBrush"] = dark ? "#2A3657" : "#E3E8F8",
            ["MtLineStrong"] = dark ? "#3A4870" : "#CBD5EA",
            ["TextFillColorPrimaryBrush"] = dark ? "#DBE3F4" : "#33415C",
            ["TextFillColorSecondaryBrush"] = dark ? "#A3AEC7" : "#5D6984",
            ["MtStrong"] = dark ? "#F3F6FC" : "#1F2A44",
            ["MtDanger"] = dark ? "#FF7D9F" : "#D9466F",
            ["HyperlinkButtonForeground"] = dark ? "#7FD0F5" : "#1679B8",
            ["HyperlinkButtonForegroundPointerOver"] = dark ? "#9EDCF8" : "#3AAEE8",
            ["HyperlinkButtonForegroundPressed"] = dark ? "#4CBBEF" : "#1679B8",
            ["ProgressBarForeground"] = dark ? "#4CBBEF" : "#3AAEE8",
            ["ProgressBarBackground"] = dark ? "#15304A" : "#E5F5FD",
            ["AccentFillColorDefaultBrush"] = accent,
            ["AccentFillColorSecondaryBrush"] = accentHover,
            ["AccentFillColorTertiaryBrush"] = accentPressed,
            ["TextOnAccentFillColorPrimaryBrush"] = onAccent,
        };
        foreach (var (suffix, color) in new[] { ("", accent), ("PointerOver", accentHover), ("Pressed", accentPressed) })
        {
            colors["AccentButtonBackground" + suffix] = color;
            colors["AccentButtonBorderBrush" + suffix] = color;
            colors["AccentButtonForeground" + suffix] = onAccent;
            colors["ToggleSwitchFillOn" + suffix] = color;
            colors["ToggleSwitchStrokeOn" + suffix] = color;
            colors["ToggleSwitchKnobFillOn" + suffix] = onAccent;
            colors["CheckBoxCheckBackgroundFillChecked" + suffix] = color;
            colors["CheckBoxCheckBackgroundStrokeChecked" + suffix] = color;
        }
        var dictionary = new ResourceDictionary();
        foreach (var (key, color) in colors) dictionary[key] = new SolidColorBrush(Color.Parse(color));
        return dictionary;
    }
}

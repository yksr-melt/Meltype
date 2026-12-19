// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Meltype.Config;

namespace Meltype.SettingsApp;

/// <summary>種類だけでは部品が決まらない項目の部品 (<see cref="SettingEditors"/> に項目名で登録する)。</summary>
internal static class CustomEditors
{
    public static Editor ControlKeys(EditorContext context)
    {
        static string Help(ControlKeyLayout layout) => layout switch
        {
            ControlKeyLayout.Mac => "Ctrl + J / K / L でひらがな・カタカナ・全角英数。Ctrl + N / P で次・前の候補、Ctrl + O / I で文節を伸縮します。",
            ControlKeyLayout.Atok => "標準の操作に加え、変換中に Ctrl + K で文節を縮め、Ctrl + L で伸ばします。",
            _ => "Ctrl + U / I でひらがな・カタカナ、Ctrl + O / P で半角・全角英数に変換します。Ctrl + H で直前の文字を消します。",
        };

        var layout = (ControlKeyLayout)context.Value!;
        var hint = Pages.Hint(Help(layout));
        var choice = SettingEditors.Choices(typeof(ControlKeyLayout), layout, value =>
        {
            hint.Text = Help((ControlKeyLayout)value);
            context.Set(value);
        });
        Avalonia.Automation.AutomationProperties.SetName(choice, context.Item.Title);
        return new Editor(new StackPanel { Spacing = 8, Children = { choice, hint } }, Wide: true);
    }

    /// <summary>OFF から ON にするときだけ確かめる。キャンセルなら OFF に戻す。</summary>
    public static Editor UpdatePrerelease(EditorContext context)
    {
        ToggleSwitch? toggle = null;
        toggle = SettingEditors.Switch((bool)context.Value!, async on =>
        {
            if (on && !await Dialogs.Ask(context.Owner, "プレリリース版の自動更新",
                    "プレリリース版は、正式版の前に試してもらうための版です。不具合や動作の不安定さが含まれることがあります。\n\n" +
                    "プレリリース版も自動で更新するようにしますか？ (あとから OFF に戻せます)", ok: "有効にする"))
            {
                toggle!.IsChecked = false;
                return;
            }
            context.Set(on);
        });
        return new Editor(toggle);
    }

    private const string DefaultFont = "既定";

    /// <summary>この PC のフォントから選ぶ。今は無いフォントを選んでいたら、選んだままにする。</summary>
    public static Editor Font(EditorContext context)
    {
        var current = (string?)context.Value ?? "";
        var names = FontManager.Current.SystemFonts.Select(f => f.Name).Order(StringComparer.CurrentCulture).ToList();
        if (current.Length > 0 && !names.Contains(current)) names.Insert(0, current);
        names.Insert(0, DefaultFont);
        var combo = new ComboBox { ItemsSource = names, SelectedItem = current.Length == 0 ? DefaultFont : current, MinWidth = 200, MaxDropDownHeight = 400 };
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is string name) context.Set(name == DefaultFont ? "" : name);
        };
        return new Editor(combo);
    }

    private const string AutoSymbol = "自動";

    /// <summary>
    /// 設定「記号の形」(<see cref="Settings.Symbols"/>): 打った記号ごとに、自動か選べる形 (<see cref="SymbolRow.Forms"/>) のどれかを選ぶ。
    /// 対になる記号は開きと閉じを 1 つで選ぶ。自動を選んだ記号は設定の値から消す。
    /// </summary>
    public static Editor Symbols(EditorContext context)
    {
        var symbols = new Dictionary<string, string>((Dictionary<string, string>)context.Value!);
        var cells = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var row in SymbolRow.All)
        {
            List<string?> forms = [null, .. row.Forms];
            var choice = new ComboBox
            {
                ItemsSource = forms.Select(f => f is null ? AutoSymbol : string.Join(" ", f.ToCharArray())).ToList(),
                SelectedIndex = forms.IndexOf(symbols.GetValueOrDefault(row.Typed)),
                MinWidth = 96,
                VerticalAlignment = VerticalAlignment.Center,
            };
            var label = string.Join(" ", row.Typed.ToCharArray());
            Avalonia.Automation.AutomationProperties.SetName(choice, label);
            choice.SelectionChanged += (_, _) =>
            {
                if (choice.SelectedIndex < 0) return;
                if (forms[choice.SelectedIndex] is { } form) symbols[row.Typed] = form;
                else symbols.Remove(row.Typed);
                context.Set(new Dictionary<string, string>(symbols));
            };
            cells.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Margin = new Avalonia.Thickness(0, 0, 24, 6),
                Children =
                {
                    new TextBlock { Text = label, Width = 32, FontFamily = new FontFamily("monospace"), VerticalAlignment = VerticalAlignment.Center },
                    choice,
                },
            });
        }
        return new Editor(cells, Wide: true);
    }
}

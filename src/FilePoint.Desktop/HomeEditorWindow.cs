using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace FilePoint.Desktop;

internal sealed class HomeEditorWindow : Window
{
    private readonly HomeLayout layout;
    private readonly string? ownerKey;
    private readonly ListBox sections = new();
    private readonly ListBox cards = new() { SelectionMode = SelectionMode.Extended };
    private readonly ComboBox destination = new() { MinWidth = 150, DisplayMemberPath = "Name" };
    private readonly CheckBox sectionVisible = new() { Content = "Show this section on Home" };
    private readonly TextBlock sectionTitle = new() { FontSize = 18, FontWeight = FontWeights.SemiBold };
    private readonly TextBlock error = new() { TextWrapping = TextWrapping.Wrap };
    private HomeSection? Section => sections.SelectedItem as HomeSection;

    internal HomeEditorWindow(Window owner, HomeLayout layout, string? ownerKey, Action<HomeLayout> save)
    {
        this.layout = layout; this.ownerKey = ownerKey; Owner = owner;
        Title = "Customise Home"; Width = Math.Min(1060, SystemParameters.WorkArea.Width - 32);
        Height = Math.Min(760, SystemParameters.WorkArea.Height - 32); MinWidth = 760; MinHeight = 680;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false;
        Background = (Brush)owner.FindResource("WindowBrush"); Foreground = (Brush)owner.FindResource("TextBrush");
        FontFamily = owner.FontFamily; FontSize = 14; UseLayoutRounding = true; UiTheme.StyleCaption(this);
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/FilePoint.Desktop;component/HomeEditorTheme.xaml", UriKind.Relative) });
        var wallpaper = owner.TryFindResource("GlassWallpaper") as ImageSource;
        if (wallpaper is not null) Resources["GlassWallpaper"] = wallpaper;
        Resources[SystemColors.WindowBrushKey] = owner.FindResource("WindowBrush");
        Resources[SystemColors.ControlBrushKey] = owner.FindResource("FieldBrush");
        Resources[SystemColors.WindowTextBrushKey] = Foreground;
        Resources[SystemColors.ControlTextBrushKey] = Foreground;
        foreach (var list in new[] { sections, cards })
        {
            list.Background = Brushes.Transparent; list.Foreground = Foreground;
            list.BorderThickness = new Thickness(0);
            list.Padding = new Thickness(0); list.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        }
        System.Windows.Automation.AutomationProperties.SetName(sections, "Home sections");
        System.Windows.Automation.AutomationProperties.SetName(cards, "Home cards");
        System.Windows.Automation.AutomationProperties.SetName(destination, "Move to section");
        sections.ItemTemplate = (DataTemplate)FindResource("HomeSectionTemplate");
        cards.ItemTemplate = (DataTemplate)FindResource("HomeCardTemplate");
        var scene = new Grid();
        if (wallpaper is not null) scene.Children.Add(new Image { Source = wallpaper, Stretch = Stretch.UniformToFill, IsHitTestVisible = false });
        scene.Children.Add(new Border { Background = new SolidColorBrush(Color.FromArgb(155, 8, 15, 21)), IsHitTestVisible = false });
        var root = new Grid { Margin = new Thickness(24) }; scene.Children.Add(root);
        root.RowDefinitions.Add(new() { Height = GridLength.Auto }); root.RowDefinitions.Add(new()); root.RowDefinitions.Add(new() { Height = GridLength.Auto });
        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 18) };
        var heading = new DockPanel { Margin = new Thickness(0, 0, 0, 20) };
        var badge = new Border { Background = (Brush)owner.FindResource("SelectedBrush"), CornerRadius = new CornerRadius(12), Width = 46, Height = 46, Margin = new Thickness(0, 0, 14, 0), Child = new IconImage { Symbol = "home", Width = 26, Height = 26, Tint = (Brush)owner.FindResource("AccentTextBrush") } };
        heading.Children.Add(badge);
        var intro = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        intro.Children.Add(new TextBlock { Text = "Make Home your own", FontSize = 25, FontWeight = FontWeights.SemiBold });
        intro.Children.Add(new TextBlock { Text = "Choose what appears on Home and arrange it your way.", Foreground = (Brush)owner.FindResource("MutedBrush"), Margin = new Thickness(0, 4, 0, 0) });
        heading.Children.Add(intro); header.Children.Add(heading);
        var options = new WrapPanel();
        options.Children.Add(new TextBlock { Text = "Columns", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        var columns = new ComboBox { Width = 120, ItemsSource = new[] { "Automatic", "1", "2", "3" }, SelectedIndex = layout.Columns, Margin = new Thickness(0, 0, 18, 8) };
        columns.SelectionChanged += (_, _) => layout.Columns = Math.Max(0, columns.SelectedIndex); options.Children.Add(columns);
        Toggle("Compact cards", layout.CompactCards, value => layout.CompactCards = value);
        Toggle("Show details", layout.ShowDetails, value => layout.ShowDetails = value);
        Toggle("Capacity bars", layout.ShowCapacity, value => layout.ShowCapacity = value);
        Toggle("Disconnected drives", layout.ShowUnavailableDrives, value => layout.ShowUnavailableDrives = value);
        var optionContent = new StackPanel();
        optionContent.Children.Add(new TextBlock { Text = "Card appearance", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12) });
        optionContent.Children.Add(options); header.Children.Add(Surface(optionContent, new Thickness(16, 14, 16, 6))); root.Children.Add(header);
        var body = new Grid(); body.ColumnDefinitions.Add(new() { Width = new GridLength(240) }); body.ColumnDefinitions.Add(new()); Grid.SetRow(body, 1); root.Children.Add(body);
        var left = new DockPanel();
        var leftTitle = new TextBlock { Text = "Sections", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) }; DockPanel.SetDock(leftTitle, Dock.Top); left.Children.Add(leftTitle);
        var sectionTools = new StackPanel { Margin = new Thickness(0, 14, 0, 0) }; DockPanel.SetDock(sectionTools, Dock.Bottom);
        var sectionEditing = new WrapPanel(); var sectionOrdering = new WrapPanel(); sectionTools.Children.Add(sectionEditing); sectionTools.Children.Add(sectionOrdering);
        Button(sectionEditing, "New…", () => { string? name = Ask(this, "New section", "New section"); if (name is null) return; var item = new HomeSection { Name = name }; layout.Sections.Add(item); Refresh(item.Id); });
        Button(sectionEditing, "Rename…", () => { if (Section is not { } section) return; string? name = Ask(this, "Rename section", section.Name); if (name is not null) { section.Name = name; Refresh(section.Id); } });
        Button(sectionOrdering, "↑", () => ShiftSection(-1), "Move section up"); Button(sectionOrdering, "↓", () => ShiftSection(1), "Move section down");
        Button(sectionOrdering, "Remove", () => { if (Section is not { } section || layout.Sections.Count == 1) return; layout.RemoveSection(section.Id); Refresh(); });
        left.Children.Add(sectionTools); left.Children.Add(sections);
        var leftSurface = Surface(left, new Thickness(14)); leftSurface.Margin = new Thickness(0, 0, 14, 0); body.Children.Add(leftSurface);
        var right = new DockPanel(); var rightSurface = Surface(right, new Thickness(16)); Grid.SetColumn(rightSurface, 1); body.Children.Add(rightSurface);
        var rightHeader = new StackPanel(); DockPanel.SetDock(rightHeader, Dock.Top);
        rightHeader.Children.Add(sectionTitle);
        rightHeader.Children.Add(new TextBlock { Text = "Tick cards to show them. Select a row to arrange it.", Foreground = (Brush)owner.FindResource("MutedBrush"), FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 12) });
        sectionVisible.Margin = new Thickness(0, 0, 0, 12); rightHeader.Children.Add(sectionVisible);
        sectionVisible.Click += (_, _) => { if (Section is { } section) section.Visible = sectionVisible.IsChecked == true; };
        right.Children.Add(rightHeader);
        var cardTools = new StackPanel { Margin = new Thickness(0, 14, 0, 0) }; DockPanel.SetDock(cardTools, Dock.Bottom);
        var ordering = new WrapPanel();
        Button(ordering, "Pin folder…", PinFolder);
        var renameCard = Button(ordering, "Rename…", () => { if (cards.SelectedItems.Count != 1 || cards.SelectedItem is not HomeShortcut card) return; string? name = Ask(this, "Rename card", card.DisplayName); if (name is not null) { card.Title = name; RefreshCards(card.Id); } });
        var earlier = Button(ordering, "↑", () => ShiftCards(-1), "Move card earlier"); var later = Button(ordering, "↓", () => ShiftCards(1), "Move card later");
        var unpin = Button(ordering, "Unpin", () => { foreach (var card in cards.SelectedItems.Cast<HomeShortcut>().Where(card => card.Custom).ToArray()) layout.SectionOf(card.Id).Items.Remove(card); RefreshCards(); });
        cardTools.Children.Add(ordering);
        var moving = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        var move = new Button { Content = "Move", ToolTip = "Move to section", Margin = new Thickness(8, 0, 0, 0) }; DockPanel.SetDock(move, Dock.Right);
        move.Click += (_, _) => { if (destination.SelectedItem is not HomeSection target) return; foreach (var card in cards.SelectedItems.Cast<HomeShortcut>().ToArray()) layout.Move(card.Id, target.Id); RefreshCards(); };
        renameCard.IsEnabled = earlier.IsEnabled = later.IsEnabled = unpin.IsEnabled = move.IsEnabled = false;
        cards.SelectionChanged += (_, _) =>
        {
            renameCard.IsEnabled = cards.SelectedItems.Count == 1;
            earlier.IsEnabled = later.IsEnabled = move.IsEnabled = cards.SelectedItems.Count > 0;
            unpin.IsEnabled = cards.SelectedItems.Cast<HomeShortcut>().Any(card => card.Custom);
        };
        System.Windows.Automation.AutomationProperties.SetName(move, "Move to section");
        moving.Children.Add(move); moving.Children.Add(destination); cardTools.Children.Add(moving); right.Children.Add(cardTools); right.Children.Add(cards);
        var footer = new DockPanel { Margin = new Thickness(0, 18, 0, 0), LastChildFill = true }; Grid.SetRow(footer, 2); root.Children.Add(footer);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var cancel = new Button { Content = "Cancel", IsCancel = true, Margin = new Thickness(0, 0, 8, 0) };
        var apply = new Button { Content = "Save changes", IsDefault = true, Style = (Style)owner.FindResource("PrimaryButton") };
        apply.Click += (_, _) => { try { save(layout); DialogResult = true; } catch (Exception exception) { error.Text = "Couldn't save Home. " + exception.Message; } };
        actions.Children.Add(cancel); actions.Children.Add(apply); DockPanel.SetDock(actions, Dock.Right); footer.Children.Add(actions);
        var reset = new Button { Content = "Reset layout", HorizontalAlignment = HorizontalAlignment.Left, Style = (Style)owner.FindResource("QuietButton") };
        reset.Click += (_, _) =>
        {
            layout.Reset(); columns.SelectedIndex = layout.Columns;
            foreach (var child in options.Children.OfType<CheckBox>()) child.IsChecked = child.Content?.ToString() switch
            { "Compact cards" => layout.CompactCards, "Show details" => layout.ShowDetails, "Capacity bars" => layout.ShowCapacity, _ => layout.ShowUnavailableDrives };
            Refresh();
        };
        error.Foreground = (Brush)owner.FindResource("ErrorBrush");
        var notices = new StackPanel(); notices.Children.Add(reset); notices.Children.Add(new TextBlock { Text = "Changes apply when you save.", Foreground = (Brush)owner.FindResource("MutedBrush"), FontSize = 12, Margin = new Thickness(9, 3, 0, 0) }); notices.Children.Add(error); footer.Children.Add(notices);
        sections.SelectionChanged += (_, _) => RefreshCards(); Content = scene; Refresh();

        void Toggle(string label, bool value, Action<bool> changed)
        {
            var toggle = new CheckBox { Content = label, IsChecked = value, Margin = new Thickness(0, 0, 16, 8) };
            toggle.Click += (_, _) => changed(toggle.IsChecked == true); options.Children.Add(toggle);
        }
    }

    private Border Surface(UIElement content, Thickness padding) => new GlassBorder
    {
        Child = content, Padding = padding, CornerRadius = new CornerRadius(14),
        Background = (Brush)FindResource("SurfaceBrush"), BorderBrush = (Brush)FindResource("DividerBrush"),
        BorderThickness = new Thickness(1), Backdrop = TryFindResource("GlassWallpaper") as ImageSource
    };

    private Button Button(Panel panel, string label, Action click, string? tooltip = null)
    {
        var symbol = label switch { "New…" => "add", "Pin folder…" => "add", "Rename…" => "edit", "↑" => "arrow_upward", "↓" => "arrow_downward", "Remove" => "close", "Unpin" => "close", _ => "folder" };
        object content;
        if (label is "↑" or "↓") content = new IconImage { Symbol = symbol, Width = 17, Height = 17 };
        else
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new IconImage { Symbol = symbol, Width = 16, Height = 16, Margin = new Thickness(0, 0, 6, 0) });
            row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center }); content = row;
        }
        var button = new Button { Content = content, Style = (Style)FindResource("EditorToolButton"), Margin = new Thickness(0, 0, 6, 6), Padding = new Thickness(9, 7, 9, 7), ToolTip = tooltip ?? label };
        System.Windows.Automation.AutomationProperties.SetName(button, tooltip ?? label);
        button.Click += (_, _) => click(); panel.Children.Add(button); return button;
    }
    private void Refresh(string? sectionId = null)
    {
        sectionId ??= Section?.Id;
        sections.ItemsSource = null; sections.ItemsSource = layout.Sections;
        sections.SelectedItem = layout.Sections.FirstOrDefault(section => section.Id == sectionId) ?? layout.Sections[0];
        destination.ItemsSource = null; destination.ItemsSource = layout.Sections; destination.SelectedItem = Section;
        RefreshCards();
    }
    private void RefreshCards(string? selected = null)
    {
        cards.ItemsSource = null;
        cards.ItemsSource = Section?.Items.Where(card => card.InAccount(ownerKey) && (card.Kind != "connect" || ownerKey is null)).ToArray();
        if (selected is not null) cards.SelectedItem = Section?.Items.FirstOrDefault(card => card.Id == selected);
        sectionVisible.IsChecked = Section?.Visible == true;
        sectionTitle.Text = Section?.Name ?? "Cards";
    }
    private void ShiftSection(int direction) { if (Section is { } section) { layout.MoveSection(section.Id, direction); Refresh(section.Id); } }
    private void ShiftCards(int direction)
    {
        var selected = cards.SelectedItems.Cast<HomeShortcut>().OrderBy(card => Section!.Items.IndexOf(card)).ToArray();
        foreach (var card in direction < 0 ? selected : selected.Reverse()) layout.Shift(card.Id, direction);
        RefreshCards(selected.FirstOrDefault()?.Id);
    }
    private void PinFolder()
    {
        if (Section is not { } section) return;
        var dialog = new OpenFolderDialog { Title = "Pin folders to Home", Multiselect = true };
        if (dialog.ShowDialog(this) != true) return;
        foreach (string path in dialog.FolderNames)
        {
            var location = new BrowserLocation(path);
            layout.Pin(new HomeShortcut { Id = HomeLayout.LocalId(path), Name = location.Name, Address = location.Address, Symbol = "folder" }, section.Id);
        }
        RefreshCards();
    }

    internal static string? Ask(Window owner, string title, string initial)
    {
        var input = new TextBox { Text = initial, MaxLength = 60, Margin = new Thickness(0, 12, 0, 16) };
        var panel = new StackPanel { Margin = new Thickness(24) };
        panel.Children.Add(new TextBlock { Text = title, FontSize = 20, FontWeight = FontWeights.SemiBold }); panel.Children.Add(input);
        var window = Dialog(owner, title, panel);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = "Cancel", IsCancel = true, Margin = new Thickness(0, 0, 8, 0) };
        var save = new Button { Content = "Done", IsDefault = true, Style = (Style)owner.FindResource("PrimaryButton") };
        save.Click += (_, _) => { if (!string.IsNullOrWhiteSpace(input.Text)) window.DialogResult = true; };
        buttons.Children.Add(cancel); buttons.Children.Add(save); panel.Children.Add(buttons);
        window.Loaded += (_, _) => { input.Focus(); input.SelectAll(); };
        return window.ShowDialog() == true ? input.Text.Trim() : null;
    }
    internal static string? PickSection(Window owner, HomeLayout layout)
    {
        var choices = new ComboBox { ItemsSource = layout.Sections, DisplayMemberPath = "Name", Margin = new Thickness(0, 14, 0, 18), SelectedItem = layout.Destination("folders") };
        var panel = new StackPanel { Margin = new Thickness(24) };
        panel.Children.Add(new TextBlock { Text = "Choose a Home section", FontSize = 20 }); panel.Children.Add(choices);
        var window = Dialog(owner, "Pin to Home", panel);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = "Cancel", IsCancel = true, Margin = new Thickness(0, 0, 8, 0) };
        var pin = new Button { Content = "Pin folder", IsDefault = true, Style = (Style)owner.FindResource("PrimaryButton") };
        pin.Click += (_, _) => { if (choices.SelectedItem is not null) window.DialogResult = true; };
        buttons.Children.Add(cancel); buttons.Children.Add(pin); panel.Children.Add(buttons);
        return window.ShowDialog() == true ? (choices.SelectedItem as HomeSection)?.Id : null;
    }
    private static Window Dialog(Window owner, string title, object content)
    {
        var window = new Window { Owner = owner, Title = title, Width = 420, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = content,
            Background = (Brush)owner.FindResource("WindowBrush"), Foreground = (Brush)owner.FindResource("TextBrush"), FontFamily = owner.FontFamily };
        window.Resources[SystemColors.WindowBrushKey] = owner.FindResource("WindowBrush"); window.Resources[SystemColors.WindowTextBrushKey] = owner.FindResource("TextBrush");
        UiTheme.StyleCaption(window); return window;
    }
}

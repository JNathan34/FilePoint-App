using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Threading.Tasks;
using FilePoint.Desktop;

internal static class HomeLayoutTests
{
    internal static void Run(string directory)
    {
        string path = Path.Combine(directory, "layout-test.json");
        var layout = HomeLayout.Load(path);
        var work = new HomeSection { Id = "work", Name = "Work" }; layout.Sections.Add(work);
        var drive = new HomeShortcut { Id = HomeLayout.LocalId("C:\\"), Name = "Drive C:", Address = "C:\\", Kind = "drive" };
        layout.Discover(drive, "drives"); drive.Visible = false; drive.Title = "My SSD";
        layout.Discover(new HomeShortcut { Id = drive.Id, Name = "New volume label", Address = drive.Address, Kind = "drive" }, "drives");
        Require(!drive.Visible && drive.DisplayName == "My SSD", "Drive rediscovery preserves visibility and custom name");
        layout.Pin(new() { Id = HomeLayout.LocalId(Path.Combine(directory, "reports")), Name = "Reports", Address = Path.Combine(directory, "reports") }, work.Id);
        var pin = work.Items.Single(); layout.Move(drive.Id, work.Id, pin.Id);
        layout.MoveSection(work.Id, -4); work.Collapsed = true; layout.Columns = 2; layout.CompactCards = true;
        layout.Save(); var reopened = HomeLayout.Load(path);
        Require(reopened.Sections[0].Id == "work" && reopened.Sections[0].Collapsed, "Section order and collapse survive restart");
        Require(reopened.Sections[0].Items.Select(item => item.Id).SequenceEqual(new[] { drive.Id, pin.Id }), "Card order and section moves survive restart");
        Require(!reopened.Find(drive.Id)!.Visible && reopened.Columns == 2 && reopened.CompactCards, "Visibility and card presentation survive restart");
        Require(HomeLayout.LocalId(Path.Combine(directory, "reports") + "\\") == pin.Id, "Pin paths deduplicate trailing separators");
        reopened.Pin(new() { Id = pin.Id, Name = "Duplicate", Address = pin.Address }, "folders");
        Require(reopened.AllItems.Count(item => item.Id == pin.Id) == 1 && reopened.SectionOf(pin.Id).Id == "folders", "Repinning moves the existing folder without duplicates");
        var privatePin = new HomeShortcut { Id = "server-owner-a-folder", Owner = "owner-a", Name = "Private", Address = "filepoint:///Home/Private" };
        reopened.Pin(privatePin, "servers");
        Require(privatePin.InAccount("owner-a") && !privatePin.InAccount("owner-b") && !privatePin.InAccount(null), "Server pins stay scoped to the signed-in account");
        var cancelled = reopened.Copy(); cancelled.Sections[0].Name = "Unsaved name";
        Require(reopened.Sections[0].Name == "Work" && HomeLayout.Load(path).Sections[0].Name == "Work", "Unapplied edits leave memory and saved layout unchanged");
        int count = reopened.AllItems.Count(); reopened.RemoveSection("work");
        Require(reopened.AllItems.Count() == count, "Removing a section keeps all cards");
        reopened.Reset(); Require(reopened.Find(pin.Id) is { Custom: true, Visible: true }, "Reset preserves pinned folders");
        reopened.Save(); reopened.Sections[0].Name = "Latest"; reopened.Save();
        File.WriteAllText(path, "broken layout"); var recovered = HomeLayout.Load(path);
        Require(recovered.LoadError is not null && recovered.AllItems.Any(item => item.Id == pin.Id), "Corrupt layout recovers the previous saved pins");
        recovered.Save(); Require(File.Exists(path + ".bak") && Directory.GetFiles(directory, "layout-test.json.unreadable-*").Length == 1,
            "Repair preserves the damaged layout and the valid backup");
        Console.WriteLine("Passed Home persistence, ordering, visibility, pin deduplication, account isolation, cancel, reset and backup recovery.");
    }

    internal static async Task Editor(Window owner, string path, string? snapshot)
    {
        var original = HomeLayout.Load(path);
        var section = new HomeSection { Id = "projects", Name = "Projects" }; original.Sections.Add(section);
        original.Pin(new() { Id = "fixture-one", Name = "Project notes", Address = "C:\\Example\\Notes" }, section.Id);
        original.Pin(new() { Id = "fixture-two", Name = "Reference", Address = "C:\\Example\\Reference" }, section.Id);
        bool saved = false; Exception? failure = null;
        var editor = new HomeEditorWindow(owner, original.Copy(), null, layout => { layout.Save(); saved = true; });
        editor.Loaded += async (_, _) =>
        {
            try
            {
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var lists = Descendants(editor).OfType<ListBox>().ToArray();
                var sections = lists.Single(list => AutomationProperties.GetName(list) == "Home sections");
                var cards = lists.Single(list => AutomationProperties.GetName(list) == "Home cards");
                sections.SelectedItem = sections.Items.Cast<HomeSection>().Single(value => value.Id == "projects");
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                cards.SelectedIndex = 0;
                Descendants(editor).OfType<Button>().Single(button => AutomationProperties.GetName(button) == "Move card later").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Require(((HomeShortcut)cards.Items[0]).Id == "fixture-two", "Editor reorders selected cards");
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle); editor.UpdateLayout();
                var checks = Descendants(cards).OfType<CheckBox>().ToArray();
                Require(checks.Length == 2, "Editor exposes folder visibility controls");
                checks[0].SetCurrentValue(CheckBox.IsCheckedProperty, false); checks[0].GetBindingExpression(CheckBox.IsCheckedProperty)!.UpdateSource();
                if (snapshot is not null)
                {
                    editor.UpdateLayout(); var image = new RenderTargetBitmap((int)editor.ActualWidth, (int)editor.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                    image.Render(editor); var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image)); using (var stream = File.Create(snapshot)) encoder.Save(stream);
                    editor.Width = editor.MinWidth; editor.Height = editor.MinHeight;
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle); editor.UpdateLayout();
                    Require(cards.ActualHeight > 70 && sections.ActualHeight > 70, "Editor keeps both lists usable at its minimum size");
                    var compact = new RenderTargetBitmap((int)editor.ActualWidth, (int)editor.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                    compact.Render(editor); var compactEncoder = new PngBitmapEncoder(); compactEncoder.Frames.Add(BitmapFrame.Create(compact));
                    using var compactStream = File.Create(Path.Combine(Path.GetDirectoryName(snapshot)!, Path.GetFileNameWithoutExtension(snapshot) + "-compact.png")); compactEncoder.Save(compactStream);
                }
                Descendants(editor).OfType<Button>().Single(button => button.Content?.ToString() == "Save changes").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            catch (Exception error) { failure = error; editor.Close(); }
        };
        editor.ShowDialog();
        if (failure is not null) throw failure;
        Require(saved && original.Sections.Single(value => value.Id == "projects").Items[0].Id == "fixture-one", "Editor saves its working copy without mutating the original");
        var reopened = HomeLayout.Load(path); var cardsAfter = reopened.Sections.Single(value => value.Id == "projects").Items;
        Require(cardsAfter[0].Id == "fixture-two" && !cardsAfter[0].Visible, "Editor visibility and ordering persist together");
        var cancelled = new HomeEditorWindow(owner, reopened.Copy(), null, _ => throw new InvalidOperationException("Cancel must not save"));
        cancelled.Loaded += (_, _) => { var list = Descendants(cancelled).OfType<ListBox>().First(); ((HomeSection)list.Items[0]).Name = "Cancelled edit"; cancelled.Close(); };
        cancelled.ShowDialog();
        Require(HomeLayout.Load(path).Sections[0].Name != "Cancelled edit", "Closing the editor discards unsaved changes");
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Console.WriteLine("Passed real Home editor controls, checkbox bindings, save, cancel and restart persistence.");
    }
    private static System.Collections.Generic.IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index); yield return child;
            foreach (var value in Descendants(child)) yield return value;
        }
    }
    private static void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
}

using System.Windows.Controls;
using System.Windows.Media;
using System.Windows;
using DeadlockAnalyser.Core.Inspection;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.Shared;

namespace DeadlockAnalyser.Inspection;

internal sealed class LockDetailsPanel : StackPanel
{
    private static readonly Brush Muted = Brushes.DarkSlateGray;
    private static readonly Brush Neutral = new SolidColorBrush(Color.FromRgb(237, 242, 247));

    internal LockDetailsPanel(LockEntry entry, StackInspection stack, string frameName)
    {
        Margin = new Thickness(4, 8, 4, 6);
        var resource = entry.Resource;
        var item = resource.Resource;
        stack.Matches.TryGetValue(entry, out var match);
        foreach (var peer in LockExplanation.BlockersAndWaiters(entry))
        {
            var held = entry.Pending ? peer : entry.Link;
            var requested = entry.Pending ? entry.Link : peer;
            var owner = LockExplanation.Identity(held);
            var waiter = LockExplanation.Identity(requested);
            var ink = entry.Pending ? LockColors.RequestedText : LockColors.HeldText;
            var panel = new StackPanel();
            panel.Children.Add(Text(entry.Pending ? $"{waiter} is blocked by {owner}" : $"{owner} blocks {waiter}", true, ink));
            panel.Children.Add(ModeRow($"{owner} holds", LockExplanation.ModeLabel(held.Request.Mode),
                LockColors.Held, LockColors.HeldText));
            panel.Children.Add(ModeRow($"{waiter} requests", LockExplanation.ModeLabel(requested.Request.Mode),
                LockColors.Requested, LockColors.RequestedText));
            Children.Add(new Border
            {
                Child = panel, BorderBrush = ink, BorderThickness = new Thickness(3, 0, 0, 0),
                Background = entry.Pending ? LockColors.Requested : LockColors.Held,
                Padding = new Thickness(10, 7, 7, 7), Margin = new Thickness(0, 0, 0, 5)
            });
        }

        Heading(entry.Exchange ? "Why this exchange?" : "Why this lock?");
        Children.Add(Text(LockExplanation.Reason(entry, match)));
        if (match != null && match.TypicalModes.Count > 0)
        {
            Heading($"Typical modes · {match.Operation}");
            foreach (var (mode, purpose) in match.TypicalModes)
            {
                var row = new DockPanel { Margin = new Thickness(0, 3, 0, 0) };
                row.Children.Add(Badge(mode, Neutral, Brushes.DarkSlateGray));
                row.Children.Add(Text(purpose));
                Children.Add(row);
            }
            var note = Text("Plans, hints and isolation can change these modes.", false, Muted);
            note.FontSize = 12;
            note.Margin = new Thickness(0, 4, 0, 0);
            Children.Add(note);
        }
        if (match != null)
        {
            Heading("Likely SQL path");
            var path = Text(stack.SqlPath(entry, frameName));
            path.ToolTip = match.Sql;
            Children.Add(path);
        }

        Children.Add(new Border { Height = 10 });
        if (entry.Exchange)
        {
            Field("Node", item.NodeId);
            Field("Wait type", item.WaitType);
            Field("Activity", entry.Link.Activity);
        }
        else
        {
            Field("Table", resource.Table == null ? item.ObjectName :
                string.Join(".", new[] { resource.Schema, resource.Table }.OfType<string>()));
            Field("Index", item.IndexName);
            if (resource.Rid != null) Field("RID", resource.Rid);
            else if (entry.HasPage) Field("Page", $"{item.Attributes["fileid"]}:{item.Attributes["pageid"]}");
            if (entry.KeyValue != null) Field("Current key", entry.KeyValue);
            else Field("Key hash", resource.KeyHash);
            if (int.TryParse(entry.Link.Participant?.Process.Attributes.GetValueOrDefault("trancount"), out int count) && count > 0)
                Field("Transaction", $"Open at capture (count {count})");
        }
        Field(entry.Exchange ? "Resource ID" : "Lock ID", item.Id);
    }

    private static TextBlock Text(string value, bool bold = false, Brush? ink = null)
    {
        var text = new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center };
        if (ink != null) text.Foreground = ink;
        return text;
    }

    private void Heading(string title)
    {
        var text = Text(title, true);
        text.Margin = new Thickness(0, 9, 0, 3);
        Children.Add(text);
    }

    private static Border Badge(string label, Brush fill, Brush ink) => new()
    {
        Background = fill, CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 1, 6, 1),
        Margin = new Thickness(0, 0, 8, 0), MinWidth = 32, VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock { Text = label, FontWeight = FontWeights.SemiBold, Foreground = ink,
            TextAlignment = TextAlignment.Center, FontSize = 13 }
    };

    private static WrapPanel ModeRow(string label, string mode, Brush fill, Brush ink)
    {
        var row = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        row.Children.Add(Text(label + "  "));
        row.Children.Add(Badge(mode, fill, ink));
        return row;
    }

    private void Field(string name, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        var row = new DockPanel();
        var label = Text(name, false, Muted);
        label.Width = 98;
        row.Children.Add(label);
        row.Children.Add(Text(value));
        Children.Add(new Border { BorderBrush = Neutral, BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(0, 4, 0, 4), Child = row });
    }
}

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

internal static class View {
    internal static T Load<T>(string resource) where T : FrameworkElement {
        using (var stream = typeof(View).Assembly.GetManifestResourceStream(resource))
            return (T)XamlReader.Load(stream);
    }
    internal static T Find<T>(this FrameworkElement root, string name) where T : class {
        var part = root.FindName(name) as T;
        if (part == null) throw new InvalidOperationException("界面缺少控件 " + name + " (" + typeof(T).Name + ")");
        return part;
    }
    internal static T Create<T>(this FrameworkElement root, string template) where T : FrameworkElement {
        return (T)((DataTemplate)root.FindResource(template)).LoadContent();
    }
    // The three views supply their own keycap and separator templates.
    internal static void AddKeys(this Panel row, IEnumerable<string> names) {
        bool first = true;
        foreach (string name in names) {
            if (!first) row.Children.Add(row.Create<TextBlock>("KeySeparator"));
            var cap = row.Create<Border>("KeyCap");
            cap.DataContext = name;
            row.Children.Add(cap);
            first = false;
        }
    }
    internal static Button OnClick(this FrameworkElement root, string name, Action click) {
        var button = root.Find<Button>(name);
        button.Click += (s,e) => click();
        return button;
    }
    internal static Visibility Visible(bool condition) { return condition ? Visibility.Visible : Visibility.Collapsed; }
}

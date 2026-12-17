using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Vors
{
    internal partial class MainWindow
    {
        private Func<ExchangeRates> getRates = ExchangeRates.Download;

        private sealed partial class WidgetWindow
        {
            private FrameworkElement CurrencyConverter()
            {
                Width = 308;
                var converter = new ConverterView(this);
                HasTemporaryData = () => converter.Edited;
                Loaded += (s, e) => converter.Refresh();
                SizeChanged += (s, e) => {
                    if (e.PreviousSize.Height > 0 && e.NewSize.Height > e.PreviousSize.Height && !closed)
                        Place(Enumerable.Empty<WidgetWindow>(), dropped: Bounds.Location);
                };
                return converter.Root;
            }

            private sealed class ConverterView
            {
                internal readonly Grid Root = new Grid();
                internal bool Edited;
                private readonly WidgetWindow owner;
                private readonly StackPanel main = new StackPanel(), rows = new StackPanel();
                private readonly Dictionary<string, string> catalog = new Dictionary<string, string>();
                private readonly Dictionary<string, TextBox> inputs = new Dictionary<string, TextBox>();
                private readonly List<string> codes;
                private readonly TextBlock status = Label("", 12, "Muted");
                private readonly Button add, refresh;
                private readonly string cache;
                private ExchangeRates book = new ExchangeRates();
                private string source;
                private decimal? amount = 120;
                private bool syncing, entered = true, valid = true, failed, cached;

                internal ConverterView(WidgetWindow owner)
                {
                    this.owner = owner;
                    cache = Path.Combine(Path.GetDirectoryName(owner.panel.widgetPath), "rates.json");
                    using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Vors.Currencies.txt"))
                    using (var reader = new StreamReader(stream))
                    {
                        string line;
                        while ((line = reader.ReadLine()) != null) catalog.Add(line.Split('\t')[0], line);
                    }
                    var saved = owner.panel.widgetSettings.Currencies;
                    codes = saved != null && saved.Length >= 2 && saved.Length <= 7 && saved.Distinct().Count() == saved.Length &&
                        saved.All(c => c != null && catalog.ContainsKey(c)) ? saved.ToList() : new List<string> { "RUB", "USD", "GEL", "BYN" };
                    source = codes[0];
                    Root.Children.Add(main);
                    main.Children.Add(rows);
                    var actions = Columns(34, double.NaN, 34);
                    actions.Height = 36;
                    add = IconAction("Добавить валюту", "Plus", () => Choose(null));
                    refresh = IconAction("Обновить курсы", "Restart", Refresh);
                    status.HorizontalAlignment = HorizontalAlignment.Center;
                    status.ToolTip = "Курсы eldro.ru\nСумма × курс исходной валюты в рублях\n÷ курс выбранной валюты в рублях";
                    Add(actions, add, 0);
                    Add(actions, status, 0, 1);
                    Add(actions, refresh, 0, 2);
                    main.Children.Add(actions);
                    try
                    {
                        if (File.Exists(cache) && new FileInfo(cache).Length < 131072)
                        {
                            book = ExchangeRates.Parse(File.ReadAllText(cache));
                            cached = true;
                        }
                    }
                    catch (Exception) { /* A missing or unreadable cache does not block a fresh quote. */ }
                    BuildRows();
                }

                internal async void Refresh()
                {
                    if (!refresh.IsEnabled) return;
                    refresh.IsEnabled = false;
                    UpdateValues();
                    try
                    {
                        var next = await Task.Run(owner.panel.getRates);
                        if (owner.closed) return;
                        book = next;
                        failed = cached = false;
                        try { File.WriteAllText(cache, next.Json); }
                        catch (IOException) { }
                        catch (UnauthorizedAccessException) { }
                    }
                    catch (Exception) { failed = true; }
                    finally
                    {
                        refresh.IsEnabled = true;
                        if (!owner.closed) UpdateValues();
                    }
                }

                private static TextBox Entry(string title)
                {
                    var box = new TextBox { Height = 34, VerticalContentAlignment = VerticalAlignment.Center,
                        FontSize = 16, BorderThickness = new Thickness(0), Padding = new Thickness(6, 0, 6, 0),
                        Background = Brushes.Transparent };
                    box.SetResourceReference(Control.ForegroundProperty, "Text");
                    box.SetResourceReference(TextBox.CaretBrushProperty, "Text");
                    AutomationProperties.SetName(box, title);
                    return box;
                }

                private void BuildRows()
                {
                    inputs.Clear();
                    rows.Children.Clear();
                    foreach (string code in codes)
                    {
                        var row = Columns(70, 5, double.NaN);
                        row.Height = 44;
                        var choose = MakeButton("Изменить " + code, () => Choose(code), 36);
                        choose.Content = code == "XAUG" ? "XAU г" : code;
                        choose.Padding = new Thickness(0);
                        Point start = new Point();
                        choose.PreviewMouseLeftButtonDown += (s, e) => start = e.GetPosition(rows);
                        choose.PreviewMouseMove += (s, e) => {
                            if (!choose.IsMouseCaptured || e.LeftButton != MouseButtonState.Pressed ||
                                Math.Abs(e.GetPosition(rows).Y - start.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                            choose.ReleaseMouseCapture();
                            DragDrop.DoDragDrop(choose, new DataObject("Vors.Row", code), DragDropEffects.Move);
                        };
                        row.AllowDrop = true;
                        row.Drop += (s, e) => {
                            string moved = e.Data.GetData("Vors.Row") as string;
                            if (moved == null || moved == code || !codes.Contains(moved)) return;
                            int destination = codes.IndexOf(code);
                            codes.Remove(moved);
                            codes.Insert(destination, moved);
                            SaveOrder();
                        };
                        if (code == codes[0])
                        {
                            choose.SetResourceReference(Control.BackgroundProperty, "Accent");
                            choose.SetResourceReference(Control.ForegroundProperty, "AccentText");
                        }
                        Add(row, choose, 0);
                        var input = Entry("Сумма в " + code);
                        input.TextAlignment = TextAlignment.Right;
                        input.GotKeyboardFocus += (s, e) => input.Dispatcher.BeginInvoke(new Action(input.SelectAll));
                        input.TextChanged += (s, e) => {
                            if (syncing) return;
                            Edited = entered = true;
                            source = code;
                            valid = ExchangeRates.ReadAmount(input.Text, out amount);
                            UpdateValues(input);
                        };
                        input.LostKeyboardFocus += (s, e) => { if (valid) UpdateValues(); };
                        input.KeyDown += (s, e) => { if (e.Key == Key.Enter) choose.Focus(); };
                        inputs.Add(code, input);
                        var frame = new Border { CornerRadius = new CornerRadius(9), Height = 36, Child = input };
                        frame.SetResourceReference(Border.BackgroundProperty, "Window");
                        Add(row, frame, 0, 2);
                        rows.Children.Add(row);
                    }
                    add.IsEnabled = codes.Count < 7;
                    UpdateValues();
                }

                private void UpdateValues(TextBox editing = null)
                {
                    syncing = true;
                    try
                    {
                        for (int i = 0; i < codes.Count; i++)
                        {
                            string code = codes[i];
                            var input = inputs[code];
                            if (input != editing && (code != source || (!input.IsKeyboardFocused && valid)))
                                input.Text = ExchangeRates.Format(book.ConvertAmount(amount, source, code), code, entered && source == code);
                            input.FontSize = input.Text.Length > 20 ? 12 : input.Text.Length > 15 ? 14 : 17;
                            string detail;
                            string tip = catalog[code].Split('\t')[1];
                            if (book.Details.TryGetValue(code, out detail)) tip += "\n" + detail;
                            ((Button)((Grid)rows.Children[i]).Children[0]).ToolTip = tip;
                            input.ToolTip = input.Text + "\n" + tip;
                        }
                        string missing = codes.FirstOrDefault(c => !book.Rubles.ContainsKey(c));
                        status.Text = !valid ? "Введите число без знака" : !refresh.IsEnabled ? "Обновление…" :
                            failed && book.Date == null ? "Курсы недоступны" :
                            missing != null ? "Нет курса " + missing :
                            failed || cached ? "Из кэша · " + book.Date :
                            codes.Any(book.Stale.Contains) ? "Устарели · " + book.Date : "ЦБ РФ · " + book.Date;
                    }
                    finally { syncing = false; }
                }

                private void Choose(string old)
                {
                    var picker = RowGrid(36, double.NaN, 35);
                    var search = Entry("Поиск по коду, названию или стране");
                    var hint = Label("Поиск валюты или страны", 13, "Muted");
                    hint.Margin = new Thickness(9, 0, 0, 0);
                    hint.IsHitTestVisible = false;
                    search.FontSize = 14;
                    search.ToolTip = "Код, название или страна";
                    search.SetResourceReference(Control.BackgroundProperty, "Window");
                    Add(picker, search, 0);
                    Add(picker, hint, 0);
                    var list = new StackPanel();
                    var scroll = new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
                    scroll.Resources[typeof(ScrollBar)] = ThemeStyle("PocketScrollBar");
                    Add(picker, scroll, 1);
                    Action close = () => { Root.Children.Remove(picker); main.Visibility = Visibility.Visible; };
                    Action filter = () => {
                        list.Children.Clear();
                        string q = search.Text.Trim();
                        hint.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
                        foreach (var item in catalog.OrderByDescending(p => p.Key.Equals(q, StringComparison.OrdinalIgnoreCase)))
                        {
                            string code = item.Key;
                            if (code == old || (old == null && codes.Contains(code)) ||
                                item.Value.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) < 0) continue;
                            var option = MakeButton(code + "   " + item.Value.Split('\t')[1], () => { close(); Change(old, code); }, 31);
                            option.HorizontalContentAlignment = HorizontalAlignment.Left;
                            option.Background = Brushes.Transparent;
                            option.ToolTip = codes.Contains(code) ? "Поменять местами" : item.Value.Split('\t')[1];
                            list.Children.Add(option);
                        }
                        if (list.Children.Count == 0) list.Children.Add(Center("Ничего не найдено", 13, "Muted"));
                        scroll.ScrollToTop();
                    };
                    search.TextChanged += (s, e) => filter();
                    picker.PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape) { close(); e.Handled = true; } };
                    var buttons = Columns(double.NaN, 6, double.NaN);
                    Add(buttons, MakeButton("Назад", close, 30), 0);
                    if (old != null && codes.Count > 2)
                        Add(buttons, MakeButton("Убрать " + old, () => { close(); Change(old, null); }, 30), 0, 2);
                    Add(picker, buttons, 2);
                    main.Visibility = Visibility.Hidden;
                    picker.Height = Math.Max(255, main.ActualHeight);
                    Root.Children.Add(picker);
                    filter();
                    search.Focus();
                }

                private void Change(string old, string next)
                {
                    int i = codes.IndexOf(old), j = codes.IndexOf(next);
                    if (i < 0) codes.Add(next);
                    else if (j >= 0) { codes[i] = next; codes[j] = old; }
                    else
                    {
                        if (source == old)
                        {
                            string target = next ?? codes.First(c => c != old);
                            amount = book.ConvertAmount(amount, old, target);
                            source = target;
                            entered = false;
                            valid = true;
                        }
                        if (next == null) codes.RemoveAt(i);
                        else codes[i] = next;
                    }
                    SaveOrder();
                }

                private void SaveOrder()
                {
                    owner.panel.widgetSettings.Currencies = codes.ToArray();
                    owner.panel.SaveWidgets();
                    BuildRows();
                }
            }
        }
    }
}

using System;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Vors
{
    internal static class BodyMassIndex
    {
        // CDC adult categories (20+). Classify before formatting the result.
        // https://www.cdc.gov/bmi/adult-calculator/bmi-categories.html
        internal static readonly string[] Categories = {
            "Недостаточная масса тела", "Нормальная масса тела", "Избыточная масса тела",
            "Ожирение I степени", "Ожирение II степени", "Ожирение III степени"
        };

        internal static int Category(decimal value)
        {
            return value < 18.5m ? 0 : value < 25 ? 1 : value < 30 ? 2 : value < 35 ? 3 : value < 40 ? 4 : 5;
        }

        internal static decimal Calculate(decimal kg, decimal cm)
        {
            return kg * 10000m / (cm * cm);
        }

        internal static string Display(decimal value, CultureInfo culture)
        {
            if (value < 0.1m) return "< 0,1";
            if (value > 9999) return "> 9999";
            decimal rounded = Math.Round(value, 1, MidpointRounding.AwayFromZero);
            return (Category(rounded) != Category(value) ? "< " : "") + rounded.ToString("0.0", culture);
        }
    }

    internal partial class MainWindow
    {
        private sealed partial class WidgetWindow
        {
            private sealed class Measurement
            {
                internal readonly TextBox Field;
                internal readonly Slider Scale;
                internal decimal Value;
                internal bool Valid;
                private bool syncing;

                internal Measurement(Grid layout, int row, string name, int min, int max, int initial, double step)
                {
                    var header = Columns(double.NaN, 86);
                    Add(header, Label(name, 14, "Text", FontWeights.SemiBold), 0);
                    Field = new TextBox {
                        Text = initial.ToString(), FontSize = 16, FontWeight = FontWeights.SemiBold,
                        MaxLength = 8, BorderThickness = new Thickness(0), Background = Brushes.Transparent,
                        VerticalContentAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center
                    };
                    Field.SetResourceReference(Control.ForegroundProperty, "Text");
                    Field.SetResourceReference(TextBox.CaretBrushProperty, "Text");
                    AutomationProperties.SetName(Field, name);
                    var frame = new Border { Child = Field, CornerRadius = new CornerRadius(8),
                        BorderThickness = new Thickness(1), Height = 30 };
                    frame.SetResourceReference(Border.BackgroundProperty, "Control");
                    frame.SetResourceReference(Border.BorderBrushProperty, "StrokeHover");
                    Field.GotKeyboardFocus += (s, e) => {
                        frame.SetResourceReference(Border.BorderBrushProperty, "Accent");
                        Field.SelectAll();
                    };
                    Field.LostKeyboardFocus += (s, e) => frame.SetResourceReference(Border.BorderBrushProperty, "StrokeHover");
                    Add(header, frame, 0, 1);
                    Add(layout, header, row);
                    Scale = new Slider { Style = ThemeStyle("Slider"), Minimum = min, Maximum = max,
                        Value = initial, TickFrequency = step, SmallChange = step, IsSnapToTickEnabled = true,
                        ToolTip = name + " · " + min + "–" + max };
                    AutomationProperties.SetName(Scale, "Шкала · " + name);
                    Add(layout, Scale, row + 1);
                    Value = initial;
                    Valid = true;
                    Scale.ValueChanged += (s, e) => {
                        if (!syncing) Field.Text = e.NewValue.ToString("0.#", Russian);
                    };
                    Field.TextChanged += (s, e) => {
                        string input = Field.Text.Trim().Replace(',', '.');
                        Valid = input.Length <= Field.MaxLength && Decimal.TryParse(input, NumberStyles.AllowDecimalPoint,
                            CultureInfo.InvariantCulture, out Value) && Value > 0;
                        if (!Valid) return;
                        // Only the thumb stops at the limit. Keep the actual input for the calculation.
                        syncing = true;
                        try { Scale.Value = Math.Max(min, Math.Min(max, (double)Value)); }
                        finally { syncing = false; }
                    };
                }

                internal bool AtLimit { get { return Scale.Value == Scale.Minimum || Scale.Value == Scale.Maximum; } }
            }

            private FrameworkElement BmiCalculator()
            {
                var layout = RowGrid(34, 32, 34, 32, 35, 101, 28);
                var weight = new Measurement(layout, 0, "Вес, кг", 35, 150, 70, 0.5);
                var height = new Measurement(layout, 2, "Рост, см", 100, 210, 175, 1);
                HasTemporaryData = () => weight.Field.Text != "70" || height.Field.Text != "175";
                var hint = Label("", 12, "Muted");
                hint.TextWrapping = TextWrapping.Wrap;
                hint.TextAlignment = TextAlignment.Center;
                Add(layout, hint, 4);

                var result = RowGrid(46, 24, 18);
                var number = Center("", 32, "Text");
                var category = Center("", 15, "Text");
                AutomationProperties.SetAutomationId(number, "BmiValue");
                AutomationProperties.SetAutomationId(category, "BmiCategory");
                AutomationProperties.SetLiveSetting(category, AutomationLiveSetting.Polite);
                Add(result, number, 0);
                Add(result, category, 1);
                var strip = new UniformGrid { Rows = 1, Height = 6, Margin = new Thickness(10, 0, 10, 0) };
                foreach (string title in BodyMassIndex.Categories)
                    strip.Children.Add(new Border { CornerRadius = new CornerRadius(3),
                        Margin = new Thickness(2, 0, 2, 0), ToolTip = title });
                Add(result, strip, 2);
                var background = new Border { CornerRadius = new CornerRadius(12), Child = result,
                    Padding = new Thickness(0, 4, 0, 9) };
                background.SetResourceReference(Border.BackgroundProperty, "Window");
                Add(layout, background, 5);
                Add(layout, Center("Ориентир для взрослых от 20 лет", 12, "Muted"), 6);

                Action refresh = () => {
                    int index = -1;
                    if (!weight.Valid || !height.Valid)
                    {
                        hint.Text = !weight.Valid ? "Укажите вес в кг больше нуля" : "Укажите рост в см больше нуля";
                        number.Text = "—";
                        category.Text = "Проверьте ввод";
                    }
                    else
                    {
                        decimal bmi = BodyMassIndex.Calculate(weight.Value, height.Value);
                        index = BodyMassIndex.Category(bmi);
                        number.Text = BodyMassIndex.Display(bmi, Russian);
                        category.Text = BodyMassIndex.Categories[index];
                        hint.Text = weight.AtLimit && height.AtLimit ? "За пределами шкал вводите числа в поля выше" :
                            weight.AtLimit ? "Другой вес? Введите его в поле «Вес, кг»" :
                            height.AtLimit ? "Другой рост? Введите его в поле «Рост, см»" :
                            "Можно вводить числа с запятой";
                    }
                    for (int i = 0; i < strip.Children.Count; i++)
                        ((Border)strip.Children[i]).SetResourceReference(Border.BackgroundProperty, i == index ? "Accent" : "Control");
                };
                weight.Field.TextChanged += (s, e) => refresh();
                height.Field.TextChanged += (s, e) => refresh();
                refresh();
                return layout;
            }
        }
    }
}

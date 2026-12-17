using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Vors
{
    internal partial class MainWindow
    {
        private static void Check(bool success, string message)
        {
            if (!success) throw new Exception(message);
        }

        private static void TestGames()
        {
            var game = new Fifteen();
            for (int round = 0; round < 500; round++)
            {
                game.Shuffle();
                int[] tiles = game.Tiles;
                Check(!game.Solved && game.Moves == 0 && tiles.OrderBy(n => n).SequenceEqual(Enumerable.Range(0, 16)), "Shuffle");
                int empty = Array.IndexOf(tiles, 0);
                int inversions = 0;
                for (int i = 0; i < 16; i++)
                    for (int j = i + 1; j < 16; j++)
                        if (tiles[j] != 0 && tiles[i] > tiles[j]) ++inversions;
                Check((inversions + empty / 4) % 2 == 1, "Unsolvable board");
                int[] before = (int[])tiles.Clone();
                Check(!game.Slide(empty ^ 5) && game.Slide(empty ^ 3) && game.Slide(empty) &&
                    before.SequenceEqual(tiles) && game.Moves == 2, "Slide");
            }
            int move;
            var cells = "XX.OO....".Replace('.', (char)0).ToCharArray();
            TicTacToe.MiniMax(cells, true, 0, out move);
            Check(move == 5, "Win");
            for (int i = 0; i < 9; ++i)
            {
                cells = new char[9];
                cells[i] = 'X';
                Check(TicTacToe.MiniMax(cells, true, 0, out move) == 0 && move != i && move >= 0, "Reply");
            }
            Console.WriteLine("OK: 500 solvable puzzles, row slides, minimax");
            var random = new Random(13);
            int outcomes = CheckHard(new char[9], false, random) + CheckHard(new char[9], true, random);
            Console.WriteLine("OK: hard mode, both starters, {0} complete games without a player win", outcomes);
            TestTournament();
        }

        private static int CheckHard(char[] cells, bool computer, Random random)
        {
            var line = TicTacToe.WinningLine(cells);
            if (line != null || !cells.Contains((char)0))
            {
                Check(line == null || cells[line[0]] != 'X', "Hard mode lost");
                return 1;
            }
            int count = 0;
            int reply = computer ? TicTacToe.ComputerMove(cells, CrossesLevel.Hard, random) : -1;
            for (int i = 0; i < 9; i++)
            {
                if (cells[i] != 0 || (computer && i != reply)) continue;
                cells[i] = computer ? 'O' : 'X';
                count += CheckHard(cells, !computer, random);
                cells[i] = (char)0;
            }
            Check(count > 0, "Invalid hard move");
            return count;
        }

        private static void TestTournament()
        {
            foreach (int delay in new[] { 100, 300, 500, 700 })
            {
                var test = new CrossesTournament(30, delay, cells => 4);
                Check(test.Advance(10, 0) && !test.Advance(9 + delay) && test.Advance(10 + delay)
                    && test.Cells[4] == 'O', "Computer delay " + delay);
            }
            int[] replies = { 3, 4, 0, 1, 2, 1, 4, 5, 6, 0 };
            int next = 0;
            var game = new CrossesTournament(10, 250, cells => replies[next++]);
            Check(game.Advance(100, 0) && !game.Advance(200, 1) && game.Advance(350)
                && !game.Advance(400, 3) && game.Advance(500, 1) && game.Advance(750)
                && game.Advance(1000, 2), "Player first, valid moves");
            Check(game.Stats.Wins == 1 && game.Stats.ThinkingMs == 500 && game.Stats.PlayingMs == 1000
                && !game.Advance(1449, 8), "Win, exclude computer delay");
            Check(game.Advance(2000) && game.Phase == RoundPhase.Computer && game.Advance(2250)
                && game.Cells[0] == 'O' && game.Advance(2500, 3) && game.Advance(2750)
                && game.Advance(3000, 4) && game.Advance(3250) && game.Stats.Losses == 1, "Computer first, loss");
            Check(game.Advance(4250) && game.Phase == RoundPhase.Player, "Player first again");
            int now = 4250;
            foreach (int i in new[] { 0, 2, 3, 7, 8 })
            {
                Check(game.Advance(now += 250, i), "Draw move");
                if (i != 8) Check(game.Advance(now += 250), "Draw reply");
            }
            Check(game.Stats.Draws == 1 && game.Stats.Games == 3 && game.Stats.Moves == 10 &&
                game.Stats.PlayingMs == 4500 && game.Stats.ThinkingMs == 2250 && game.Stats.Rating == 50, "Round totals");
            game.Advance(7500);
            game.Advance(7750);
            game.Advance(8000, 4);
            Check(game.Advance(10000) && game.Phase == RoundPhase.Finished && !game.Advance(10100, 7)
                && game.Stats.Moves == 10 && game.Stats.Games == 3, "Deadline, ignore incomplete game");
            var results = new TournamentHistory();
            results.Record(new TournamentStats());
            results.Record(game.Stats);
            for (int i = 0; i < 10; i++) results.Record(new TournamentStats { Wins = 1 });
            Check(results.Count == 11 && results.Recent.Count == 10 && results.Total.Games == 13
                && results.Total.Losses == 1 && results.Total.Rating > 88, "Weighted history");
            Console.WriteLine("OK: starts, wins, draws, losses, deadline, timing, rating and history");
        }

        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Length == 2 && args[0] == "--restart")
            {
                var target = Program.RestartSection(args);
                using (var mutex = System.Threading.Mutex.OpenExisting(RestartMutex))
                {
                    if (target != Section.Widgets || !Program.AcquireInstance(mutex, target)) return 1;
                    mutex.ReleaseMutex();
                    return 0;
                }
            }
            TestGames();
            TestExchange();
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Vors.Theme.xaml"))
                app.Resources = (ResourceDictionary)XamlReader.Load(stream);
            string temp = Path.Combine(Path.GetTempPath(), "VorsTest-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            using (var host = new SmartPocket.PocketHost(app.Dispatcher))
            {
                app.Startup += async (sender, e) =>
                {
                    try
                    {
                        await TestWidgets(host, temp, args[0]);
                        Console.WriteLine("OK: widgets, photo playback, restore, notes and switches");
                        app.Shutdown(0);
                    }
                    catch (Exception ex) { Console.Error.WriteLine(ex); app.Shutdown(1); }
                };
                int result = app.Run();
                if (Environment.GetEnvironmentVariable("VORS_TEST_RENDER") == "1") Console.WriteLine(temp);
                else Directory.Delete(temp, true);
                return result;
            }
        }

        private static readonly string RestartMutex = "Local\\" + Path.GetFileName(Assembly.GetExecutingAssembly().Location);
        private static ExchangeRates sample, live;

        private static void TestExchange()
        {
            sample = ExchangeRates.Parse(@"{""date"":""2026-01-02"",""checkedAt"":1767312000,
                ""rates"":{""RUB"":1,""USD"":80,""GEL"":30,""BYN"":25,""EUR"":90},
                ""frank"":{""EUR"":[1.1,""2026-01-02"",1767312000],""XAU"":[0.00025,""2026-01-02"",1767312000]},
                ""coins"":{""BTC"":[90000,1767312000,1767312000],""TON"":[2,1767312000,1767312000]},
                ""goods"":{""WTI"":[70,""2026-01-02"",1767312000]}}");
            Check(sample.ConvertAmount(1, "GEL", "USD") == 0.375m && sample.Rubles["EUR"] == 90 &&
                sample.Rubles["XAU"] == 320000 && sample.Rubles["XAUG"] == 320000 / 31.1034768m &&
                sample.Rubles["GRAM"] == 160 && sample.Rubles["WTI"] == 5600 && sample.Rubles["BTC"] == 7200000 &&
                sample.ConvertAmount(120, "RUB", "XYZ") == null, "Cross rates and priority");
            decimal? amount;
            Check(ExchangeRates.ReadAmount("1 234,56", out amount) && amount == 1234.56m &&
                !ExchangeRates.ReadAmount("-3", out amount) && !ExchangeRates.ReadAmount("1,2.3", out amount) &&
                ExchangeRates.Format(0.375m, "USD", false) == "0,38" &&
                ExchangeRates.Format(0.000123456m, "USD", false) == "0,00012346" &&
                ExchangeRates.Format(1.234567m, "BTC", false) == "1,2346", "Amounts and rounding");
            if (Environment.GetEnvironmentVariable("VORS_TEST_RATES") == "1")
            {
                live = ExchangeRates.Download();
                Console.WriteLine("OK: live feed {0}, {1} quotes, 120 RUB = {2} GEL", live.Date, live.Rubles.Count,
                    ExchangeRates.Format(live.ConvertAmount(120, "RUB", "GEL"), "GEL", false));
                Check(live.Rubles.Count > 150 && live.Rubles.ContainsKey("BTC"), "Live feed");
            }
        }

        private static void TestRestart(MainWindow panel)
        {
            System.Diagnostics.Process child = null;
            panel.RestartRequested += section => child = Program.StartReplacement(section);
            using (var mutex = new System.Threading.Mutex(true, RestartMutex))
            {
                var header = (Grid)((Grid)panel.panelRoot.Child).Children[0];
                Click(header.Children[2]);
                Check(child != null && !child.WaitForExit(350), "Replacement must wait for old instance");
                mutex.ReleaseMutex();
                using (child) Check(child.WaitForExit(5000) && child.ExitCode == 0, "Restart with selected tab");
            }
            Console.WriteLine("OK: restart button, process handoff, selected tab");
        }

        private static async Task TestConverter(MainWindow panel, string temp)
        {
            var root = (Grid)Body(panel, "Exchange");
            var main = (StackPanel)root.Children[0];
            var rows = (StackPanel)main.Children[0];
            var buttons = (Grid)main.Children[1];
            Func<int, TextBox> input = i => (TextBox)((Border)((Grid)rows.Children[i]).Children[1]).Child;
            Check(input(0).Text == "120" && input(1).Text == "1,5" && input(2).Text == "4", "Default rates");
            input(2).Text = "1";
            Check(input(1).Text == "0,38" && input(0).Text == "30", "Edit GEL");
            Action<string> select = code => {
                var picker = (Grid)root.Children[1];
                ((TextBox)picker.Children[0]).Text = code;
                var list = (StackPanel)((ScrollViewer)picker.Children[2]).Content;
                Click(list.Children[0]);
            };
            Click(((Grid)rows.Children[0]).Children[0]);
            select("USD");
            Check(input(0).Text == "0,38" && input(1).Text == "30", "Swap rows");
            foreach (string code in new[] { "EUR", "BTC", "WTI" }) { Click(buttons.Children[0]); select(code); }
            Check(rows.Children.Count == 7 && !buttons.Children[0].IsEnabled && input(4).Text == "0,33", "Add up to seven");
            Click(((Grid)rows.Children[2]).Children[0]);
            select("GRAM");
            Check(input(1).Text == "30" && input(2).Text == "0,1875", "Unrounded replacement");
            input(1).Text = "120";
            panel.getRates = () => { throw new IOException(); };
            Click(buttons.Children[2]);
            await Task.Delay(250);
            Check(((TextBlock)buttons.Children[1]).Text.Contains("Из кэша") && input(0).Text == "1,5", "Offline");
            Render(panel.widgets.Single(w => w.Key == "Exchange").Window, temp, "Currencies");
            if (live != null)
            {
                panel.getRates = () => live;
                Click(buttons.Children[2]);
                await Task.Delay(250);
                Check(input(0).Text == ExchangeRates.Format(120 / live.Rubles["USD"], "USD", false), "Live display");
                Render(panel.widgets.Single(w => w.Key == "Exchange").Window, temp, "Live");
                Click(((Grid)rows.Children[1]).Children[0]);
                await Task.Delay(150);
                Render(panel.widgets.Single(w => w.Key == "Exchange").Window, temp, "Picker");
                var picker = (Grid)root.Children[1];
                Click(((Grid)picker.Children[3]).Children[0]);
            }
            Check(panel.widgetSettings.Currencies.SequenceEqual(new[] { "USD", "RUB", "GRAM", "BYN", "EUR", "BTC", "WTI" }),
                "Converter order after edits");
            Console.WriteLine("OK: currency editing, swaps, add, replace and offline mode");
        }

        private static async Task TestWidgets(SmartPocket.PocketHost host, string temp, string docs)
        {
            string path = Path.Combine(temp, "panel.json");
            File.Copy(Path.Combine(docs, "Capture.png"), Path.Combine(temp, "1.png"));
            File.WriteAllText(Path.Combine(temp, "2.jpg"), "invalid");
            File.Copy(Path.Combine(docs, "Pocket.png"), Path.Combine(temp, "3.png"));
            var panel = new MainWindow(host, path);
            panel.getRates = () => sample;
            panel.widgetSettings.Folder = temp;
            panel.widgetSettings.Seconds = 5;
            panel.OpenPanel(Section.Widgets);
            TestRestart(panel);
            Check(panel.widgets.Count == 10 && panel.widgets.All(item => !item.Placement.Enabled), "Defaults");
            foreach (var item in panel.widgets)
            {
                item.Switch.IsChecked = true;
                item.Switch.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Check(item.Window != null && item.Window.IsVisible && !item.Window.Topmost && !item.Window.ShowInTaskbar, item.Key);
                // Prevent a click on the desktop from changing the fixture during the timed tests.
                if (item.Key == "Exchange") item.Window.IsHitTestVisible = false;
            }
            panel.ArrangeWidgets();
            await Task.Delay(600);
            Render(panel, temp, "Panel");
            foreach (var item in panel.widgets) Render(item.Window, temp, item.Key);
            ApplyTheme(PanelTheme.Light);
            await Task.Delay(100);
            Render(panel, temp, "Light");

            var photo = (Grid)Body(panel, "Photo");
            var image = (Image)((Grid)((Border)photo.Children[0]).Child).Children[0];
            Check((string)image.ToolTip == "1.png", "First image");
            await Task.Delay(5100);
            Check((string)image.ToolTip == "3.png", "Skip invalid image");
            Click(((Grid)photo.Children[1]).Children[2]);
            Click(((Grid)photo.Children[1]).Children[3]);
            await Task.Delay(400);
            Check((string)image.ToolTip == "1.png", "Slideshow loop");
            await TestConverter(panel, temp);
            TestBmi(panel, temp);
            await TestStopwatch(panel, temp);
            var timer = (Grid)Body(panel, "Timer");
            var start = (Button)((Grid)timer.Children[2]).Children[0];
            Click(start);
            await Task.Delay(1150);
            Click(start);
            Check(((TextBlock)timer.Children[0]).Text == "04:59", "Timer");
            var crosses = (ContentControl)Body(panel, "Crosses");
            var board = (UniformGrid)((Grid)crosses.Content).Children[1];
            Click(board.Children[0]);
            Click(board.Children[1]);
            Check(board.Children.OfType<Button>().Count(b => (string)b.Content != "") == 1, "No double move");
            await Task.Delay(130);
            Render(panel.widgets.Single(w => w.Key == "Crosses").Window, temp, "Computer");
            await Task.Delay(290);
            Check(board.Children.OfType<Button>().Count(b => (string)b.Content != "") == 2, "Computer move");
            CheckBoardAccessibility(board);
            await TestTournamentWidget(panel, crosses, temp);
            ((TextBox)Body(panel, "Edit")).Text = "Проверка";
            await Task.Delay(600);
            var days = (Grid)Body(panel, "Calendar");
            var months = (Grid)days.Children[0];
            var month = (Button)months.Children[1];
            string current = (string)month.Content;
            Click(months.Children[2]);
            Check((string)month.Content != current, "Next month");
            Click(month);
            Check((string)month.Content == current, "Today");
            var positions = panel.widgets.Select(item => item.Placement.X).ToArray();
            panel.AllowClose();
            foreach (var item in panel.widgets) item.Window.Close();
            panel.Close();
            var restored = new MainWindow(host, path);
            restored.getRates = () => { throw new IOException(); };
            restored.RestoreWidgets();
            Check(restored.widgetSettings.Currencies.Length == 7 && restored.widgetSettings.Currencies[0] == "USD",
                "Restore converter order");
            Check(restored.widgets.All(item => item.Window != null) &&
                positions.SequenceEqual(restored.widgets.Select(item => item.Placement.X)), "Layout");
            Check(((TextBox)Body(restored, "Edit")).Text == "Проверка", "Note");
            var restoredBmi = (Grid)Body(restored, "Bmi");
            Check(MeasurementField(restoredBmi, 0).Text == "70" && MeasurementField(restoredBmi, 2).Text == "175",
                "Measurements must not persist");
            Check(restored.widgetSettings.CrossesMuted && restored.widgetSettings.CrossesDelayMs == 100
                && restored.widgetSettings.CrossesDifficulty == CrossesLevel.Normal && restored.widgetSettings.Tournaments.Count == 2
                && restored.widgetSettings.Tournaments.Total.Games == 2, "Tournament restore");
            foreach (var item in restored.widgets)
            {
                item.Window.Close();
                Check(item.Switch.IsChecked == false && !item.Placement.Enabled && item.Window == null, "Close");
            }
            restored.AllowClose();
            restored.Close();
        }

        private static TextBox MeasurementField(Grid grid, int row)
        {
            return (TextBox)((Border)((Grid)grid.Children[row]).Children[1]).Child;
        }

        private static void TestBmi(MainWindow panel, string temp)
        {
            decimal[] thresholds = { 18.5m, 25, 30, 35, 40 };
            for (int i = 0; i < thresholds.Length; i++)
            {
                decimal limit = thresholds[i];
                Check(BodyMassIndex.Category(limit - 0.001m) == i && BodyMassIndex.Category(limit) == i + 1,
                    "BMI category boundary " + limit);
            }
            var window = panel.widgets.Single(w => w.Key == "Bmi").Window;
            var grid = (Grid)Body(panel, "Bmi");
            var weight = MeasurementField(grid, 0);
            var height = MeasurementField(grid, 2);
            var kg = (Slider)grid.Children[1];
            var cm = (Slider)grid.Children[3];
            var hint = (TextBlock)grid.Children[4];
            var output = (Grid)((Border)grid.Children[5]).Child;
            var number = (TextBlock)output.Children[0];
            var category = (TextBlock)output.Children[1];
            Check(kg.Minimum == 35 && kg.Maximum == 150 && cm.Minimum == 100 && cm.Maximum == 210 &&
                number.Text == "22,9" && category.Text == "Нормальная масса тела", "BMI defaults");
            foreach (double value in new[] { 35.0, 150.0 })
            {
                kg.Value = value;
                Check(weight.Text == value.ToString() && hint.Text.Contains("Введите"), "Weight endpoint");
            }
            window.UpdateLayout();
            Render(window, temp, "BmiLimit");
            kg.Value = 65.5;
            Check(weight.Text == "65,5", "Half kilogram");
            foreach (double value in new[] { 100.0, 210.0 })
            {
                cm.Value = value;
                Check(height.Text == value.ToString() && hint.Text.Contains("Введите"), "Height endpoint");
            }
            weight.Text = "160,5";
            height.Text = "220.5";
            Check(kg.Value == 150 && cm.Value == 210 && number.Text == "33,0" &&
                category.Text == "Ожирение I степени", "Manual values above limits");
            weight.Text = "32";
            height.Text = "80";
            Check(kg.Value == 35 && cm.Value == 100 && number.Text == "50,0", "Manual values below limits");
            foreach (string invalid in new[] { "", "0", "-1", "abc", "1.2,3", "NaN" })
            {
                height.Text = invalid;
                Check(number.Text == "—", "Invalid height");
            }
            height.Text = "200";
            weight.Text = "99,99";
            Check(number.Text == "< 25,0" && category.Text == "Нормальная масса тела", "Round after classification");
            weight.Text = "0";
            Check(number.Text == "—", "Zero weight");
            weight.Text = "100";
            Check(number.Text == "25,0" && category.Text == "Избыточная масса тела", "Corrected weight");
            window.UpdateLayout();
            Render(window, temp, "BmiLight");
            Console.WriteLine("OK: BMI categories, manual input, slider limits and validation");
        }

        private static async Task TestStopwatch(MainWindow panel, string temp)
        {
            var grid = (Grid)Body(panel, "Stopwatch");
            var display = (TextBlock)((Viewbox)grid.Children[0]).Child;
            var buttons = (Grid)grid.Children[1];
            var lap = (Button)buttons.Children[1];
            var latest = (TextBlock)grid.Children[3];
            Check(!lap.IsEnabled, "Stopwatch idle");
            Click(buttons.Children[0]);
            for (int i = 0; i < 4; ++i) { await Task.Delay(100); Click(lap); }
            Click(buttons.Children[0]);
            var elapsed = display.Text;
            await Task.Delay(100);
            Check(elapsed != "00:00,00" && display.Text == elapsed && !lap.IsEnabled &&
                latest.Text.StartsWith("Круг 4") && ((TextBlock)grid.Children[5]).Text.StartsWith("Круг 2"), "Pause and laps");
            Render(panel.widgets.Single(w => w.Key == "Stopwatch").Window, temp, "Laps");
            Click(buttons.Children[0]);
            await Task.Delay(100);
            Check(display.Text != elapsed, "Resume");
            Click(buttons.Children[2]);
            Check(display.Text == "00:00,00" && latest.Text == "—" && !lap.IsEnabled, "Reset");
            Console.WriteLine("OK: stopwatch, laps, pause, resume and reset");
        }

        private static void CheckBoardAccessibility(UniformGrid board)
        {
            for (int i = 0; i < 9; i++)
            {
                var button = (Button)board.Children[i];
                var peer = UIElementAutomationPeer.CreatePeerForElement(button);
                var mark = (string)button.Content;
                Check(peer.GetName() == "Клетка " + (i + 1) &&
                    peer.GetItemStatus() == (mark == "" ? "Свободно" : mark), "Cell automation " + i);
            }
        }

        private static async Task TestTournamentWidget(MainWindow panel, ContentControl crosses, string temp)
        {
            var window = panel.widgets.Single(w => w.Key == "Crosses").Window;
            Func<Grid> page = () => (Grid)crosses.Content;
            Click(((Grid)page().Children[0]).Children[1]);
            Check(panel.widgetSettings.CrossesMuted, "Mute");
            Click(((Grid)page().Children[0]).Children[2]);
            await Task.Delay(140);
            Render(window, temp, "Options");
            Click(((UniformGrid)page().Children[1]).Children[0]);
            Check(panel.widgetSettings.CrossesDifficulty == CrossesLevel.Easy, "Easy");
            Click(((UniformGrid)page().Children[1]).Children[1]);
            Click(((UniformGrid)page().Children[4]).Children[3]);
            Click(page().Children[6]);
            var first = (UniformGrid)page().Children[1];
            Click(first.Children[0]);
            await Task.Delay(220);
            Check(!first.IsHitTestVisible && panel.widgetSettings.CrossesDelayMs == 700, "Slow reply");
            Click(((Grid)page().Children[2]).Children[1]);
            await Task.Delay(600);
            Check(first.Children.OfType<Button>().All(b => (string)b.Content == ""), "Cancel pending reply");
            Click(first.Children[0]);
            await Task.Delay(820);
            Click(((Grid)page().Children[2]).Children[2]);
            Click(page().Children[4]);
            Click(((UniformGrid)page().Children[4]).Children[0]);
            Click(page().Children[6]);
            Click(((UniformGrid)page().Children[3]).Children[0]);
            await Task.Delay(150);
            Render(window, temp, "Setup");
            for (int n = 0; n < 2; n++)
            {
                Click(page().Children[5]);
                var top = (Grid)page().Children[0];
                Check(((TextBlock)top.Children[0]).Text == "00:30", "Duration");
                var board = (UniformGrid)page().Children[1];
                CheckBoardAccessibility(board);
                for (int i = 0; i < 5; i++)
                {
                    Click(board.Children.OfType<Button>().First(b => (string)b.Content == ""));
                    await Task.Delay(220);
                    if (!board.IsHitTestVisible) break;
                }
                Render(window, temp, "Round");
                await Task.Delay(1350);
                CheckBoardAccessibility(board);
                Check(board.Children.OfType<Button>().Count(b => (string)b.Content == "O") == 1
                    && board.Children.OfType<Button>().All(b => (string)b.Content != "X"), "Auto restart");
                if (n == 1 && Environment.GetEnvironmentVariable("VORS_TEST_TIMEOUT") == "1")
                    await Task.Delay(30000);
                else Click(((Grid)page().Children[2]).Children[1]);
                await Task.Delay(150);
                Render(window, temp, "Results");
                Check(panel.widgetSettings.Tournaments.Total.Games == n + 1, "Record once");
                Click(((Grid)page().Children[7]).Children[0]);
                await Task.Delay(150);
                Render(window, temp, "Progress");
                for (int metric = 1; metric <= 2; metric++)
                {
                    Click(((UniformGrid)page().Children[3]).Children[metric]);
                    await Task.Delay(100);
                    var plot = (Grid)page().Children[4];
                    Check(((UniformGrid)plot.Children[1]).Children.Count == n + 1 &&
                        ((TextBlock)plot.Children[0]).Text.EndsWith(metric == 1 ? "%" : "с"), "Progress metric");
                    Render(window, temp, "Metric" + metric);
                }
                Click(page().Children[9]);
            }
            Click(page().Children[5]);
            Click(((Grid)page().Children[2]).Children[1]);
            Check(panel.widgetSettings.Tournaments.Count == 2, "Empty tournament");
            Click(((Grid)page().Children[4]).Children[1]);
            Click(((Grid)page().Children[6]).Children[0]);
            var classic = (UniformGrid)page().Children[1];
            Check((string)((Button)classic.Children[0]).Content == "X", "Keep classic game");
            var together = (CheckBox)((Grid)page().Children[2]).Children[0];
            together.IsChecked = true;
            Click(together);
            foreach (int i in new[] { 0, 3, 1, 4, 2 }) Click(classic.Children[i]);
            Check(((TextBlock)((Border)((Grid)page().Children[0]).Children[0]).Child).Text == "Победа · X", "Two players");
            Console.WriteLine("OK: tournament UI, score, sound switch, return to classic");
        }

        private static UIElement Body(MainWindow panel, string key)
        {
            var window = panel.widgets.Single(w => w.Key == key).Window;
            return ((StackPanel)((Border)window.Content).Child).Children[1];
        }

        private static void Click(UIElement button)
        {
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }

        private static void Render(Window window, string temp, string name)
        {
            if (Environment.GetEnvironmentVariable("VORS_TEST_RENDER") != "1") return;
            var bitmap = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render((Visual)window.Content);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using (var file = File.Create(Path.Combine(temp, name + ".png"))) png.Save(file);
        }
    }
}

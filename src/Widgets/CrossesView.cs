using System;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Vors
{
    internal partial class MainWindow
    {
        private sealed partial class WidgetWindow
        {
            private ContentControl crossesPage;
            private FrameworkElement classic;
            private TournamentHistory history;
            private int tournamentSeconds = 60;
            private CrossesTournament tournament;
            private Stopwatch tournamentClock;
            private UniformGrid tournamentBoard;
            private TextBlock remaining, score;
            private TurnBadge turnLabel;
            private Random gameRandom;
            private static readonly int[] Delays = { 100, 300, 500, 700 };

            private static string LevelName(CrossesLevel level)
            {
                return level == CrossesLevel.Hard ? "Хард" : level == CrossesLevel.Normal ? "Обычный" : "Лёгкий";
            }

            private string LevelTitle { get { return LevelName(panel.widgetSettings.CrossesDifficulty); } }

            private int ChooseComputerMove(char[] cells)
            {
                return TicTacToe.ComputerMove(cells, panel.widgetSettings.CrossesDifficulty, gameRandom);
            }

            private sealed class TurnBadge : Border
            {
                private readonly TextBlock label = new TextBlock { FontSize = 12, FontWeight = FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(Color.FromRgb(22, 38, 34)) };

                internal TurnBadge()
                {
                    Child = label;
                    Padding = new Thickness(9, 3, 9, 3);
                    CornerRadius = new CornerRadius(12);
                    HorizontalAlignment = HorizontalAlignment.Center;
                    VerticalAlignment = VerticalAlignment.Center;
                }

                internal void ShowTurn(string text, RoundPhase phase)
                {
                    label.Text = text;
                    var target = phase == RoundPhase.Player ? Color.FromRgb(115, 230, 163) :
                        phase == RoundPhase.Computer ? Color.FromRgb(255, 215, 97) : Color.FromRgb(183, 212, 255);
                    var old = Background as SolidColorBrush;
                    var brush = new SolidColorBrush(target);
                    Background = brush;
                    if (old != null && SystemParameters.ClientAreaAnimation)
                        brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(old.Color, target,
                            TimeSpan.FromMilliseconds(65)) { FillBehavior = FillBehavior.Stop });
                }
            }

            private FrameworkElement Crosses()
            {
                gameRandom = new Random();
                if (!Delays.Contains(panel.widgetSettings.CrossesDelayMs)) panel.widgetSettings.CrossesDelayMs = 300;
                history = panel.widgetSettings.Tournaments ?? new TournamentHistory();
                panel.widgetSettings.Tournaments = history;
                tournamentClock = new Stopwatch();
                classic = ClassicGame();
                crossesPage = new ContentControl { Content = classic, Height = 308,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch };
                timer.Interval = TimeSpan.FromMilliseconds(16);
                timer.Tick += (s, e) => UpdateTournament(-1);
                Closed += (s, e) => { if (tournament != null) SaveTournament(); };
                return crossesPage;
            }

            private static Button GameButton(string text, Action action, bool primary = false)
            {
                var button = MakeButton(text, action, 30);
                button.Padding = new Thickness(0);
                if (primary)
                {
                    button.SetResourceReference(Control.BackgroundProperty, "Accent");
                    button.SetResourceReference(Control.ForegroundProperty, "AccentText");
                }
                return button;
            }

            private void PlayCue(GameCue cue)
            {
                if (!panel.widgetSettings.CrossesMuted) GameSounds.Play(cue);
            }

            private Button SoundButton()
            {
                var button = IconAction("Звук", "Volume", () =>
                {
                    panel.widgetSettings.CrossesMuted = !panel.widgetSettings.CrossesMuted;
                    panel.SaveWidgets();
                    PlayCue(GameCue.Move);
                });
                Action refresh = () =>
                {
                    bool muted = panel.widgetSettings.CrossesMuted;
                    button.Content = Glyph(muted ? "Mute" : "Volume", "Muted", 16);
                    button.ToolTip = muted ? "Включить звук" : "Выключить звук";
                    AutomationProperties.SetName(button, (string)button.ToolTip);
                };
                button.Click += (s, e) => refresh();
                button.Loaded += (s, e) => refresh();
                return button;
            }

            private static Grid Pair(Button first, Button second)
            {
                var row = Columns(double.NaN, 6, double.NaN);
                Add(row, first, 0);
                Add(row, second, 0, 2);
                return row;
            }

            private static string DelayName(int ms)
            {
                return "0," + ms / 100 + " с";
            }

            private void GameOptions(bool forTournament)
            {
                var settings = panel.widgetSettings;
                var page = RowGrid(40, 42, 48, 34, 42, 56, 46);
                Add(page, Center("Сложность", 18, "Text"), 0);
                var levels = new UniformGrid { Rows = 1 };
                foreach (var level in new[] { CrossesLevel.Easy, CrossesLevel.Normal, CrossesLevel.Hard })
                {
                    var choice = GameButton(LevelName(level), () =>
                    {
                        if (settings.CrossesDifficulty == level) return;
                        settings.CrossesDifficulty = level;
                        panel.SaveWidgets();
                        resetClassic();
                        GameOptions(forTournament);
                    }, settings.CrossesDifficulty == level);
                    choice.Margin = new Thickness(2, 0, 2, 0);
                    levels.Children.Add(choice);
                }
                Add(page, levels, 1);
                Add(page, Instructions(settings.CrossesDifficulty == CrossesLevel.Hard ?
                    "Компьютер играет без ошибок.\nЛучший результат — ничья." :
                    settings.CrossesDifficulty == CrossesLevel.Normal ? "Компьютер иногда ошибается." :
                    "Компьютер ходит наугад."), 2);
                Add(page, Center("Время хода компьютера", 14, "Text"), 3);
                var speeds = new UniformGrid { Rows = 1 };
                foreach (int delay in Delays)
                {
                    var choice = GameButton(DelayName(delay), () =>
                    {
                        settings.CrossesDelayMs = delay;
                        panel.SaveWidgets();
                        GameOptions(forTournament);
                    }, delay == settings.CrossesDelayMs);
                    choice.Margin = new Thickness(2, 0, 2, 0);
                    speeds.Children.Add(choice);
                }
                Add(page, speeds, 4);
                Add(page, Instructions("Настройки общие для игры и турнира.\nСмена уровня начнёт новую партию."), 5);
                Add(page, GameButton("Готово", () =>
                {
                    if (forTournament) TournamentSetup();
                    else crossesPage.Content = classic;
                }, true), 6);
                crossesPage.Content = page;
            }

            private void TournamentSetup()
            {
                var page = RowGrid(40, 50, 36, 40, 56, 44, 42);
                Add(page, Center("Турнир на время", 19, "Text"), 0);
                Add(page, Instructions("Вы играете за X, компьютер за O.\nНачинаете по очереди. Сначала вы."), 1);
                Add(page, Center("Длительность турнира", 13, "Text"), 2);
                var choices = new UniformGrid { Rows = 1 };
                foreach (int duration in new[] { 30, 60, 180, 300 })
                {
                    string label = duration < 60 ? duration + " с" : duration / 60 + " мин";
                    var button = GameButton(label, () =>
                    {
                        tournamentSeconds = duration;
                        TournamentSetup();
                    }, duration == tournamentSeconds);
                    button.Margin = new Thickness(2, 0, 2, 0);
                    choices.Children.Add(button);
                }
                Add(page, choices, 3);
                var options = GameButton("Сложность и скорость", () => GameOptions(true));
                options.Content = ActionContent("Settings", LevelTitle + "   ·   Ход за " + DelayName(panel.widgetSettings.CrossesDelayMs));
                Add(page, options, 4);
                Add(page, GameButton("Начать турнир", StartTournament, true), 5);
                Add(page, Pair(GameButton("К игре", () => crossesPage.Content = classic),
                    GameButton("Прогресс", ShowProgress)), 6);
                crossesPage.Content = page;
            }

            private static TextBlock Instructions(string text)
            {
                var label = Center(text, 12, "Muted");
                label.TextAlignment = TextAlignment.Center;
                return label;
            }

            private void StartTournament()
            {
                tournament = new CrossesTournament(tournamentSeconds, panel.widgetSettings.CrossesDelayMs, ChooseComputerMove);
                tournament.Stats.Difficulty = LevelTitle;
                var page = RowGrid(31, 240, 37);
                var top = Columns(54, double.NaN, 26);
                remaining = Label("", 17, "Accent", FontWeights.Bold);
                turnLabel = new TurnBadge();
                Add(top, remaining, 0);
                Add(top, turnLabel, 0, 1);
                Add(top, SoundButton(), 0, 2);
                Add(page, top, 0);
                tournamentBoard = Board(3, UpdateTournament);
                Add(page, tournamentBoard, 1);
                var bottom = Columns(double.NaN, 82);
                score = Label("", 13, "Text", FontWeights.SemiBold);
                score.ToolTip = "Ваши победы, ничьи и поражения";
                Add(bottom, score, 0);
                Add(bottom, GameButton("Завершить", FinishTournament), 0, 1);
                Add(page, bottom, 2);
                crossesPage.Content = page;
                PlayCue(GameCue.Start);
                tournamentClock.Restart();
                RenderRound();
                UpdateTournament(-1);
                timer.Start();
            }

            private void UpdateTournament(int cell)
            {
                if (tournament == null) return;
                long now = tournamentClock.ElapsedMilliseconds;
                long left = Math.Max(0, (tournament.DurationMs - now + 999) / 1000);
                remaining.Text = String.Format("{0:00}:{1:00}", left / 60, left % 60);
                var before = tournament.Phase;
                if (!tournament.Advance(now, cell)) return;
                if (tournament.Phase == RoundPhase.Finished)
                {
                    FinishTournament();
                    return;
                }
                RenderRound();
                if (tournament.Phase == RoundPhase.Result)
                    PlayCue(tournament.Winner == 'X' ? GameCue.Win : tournament.Winner == 'O' ? GameCue.Loss : GameCue.Draw);
                else if (before != RoundPhase.Result)
                    PlayCue(before == RoundPhase.Player ? GameCue.Move : GameCue.Reply);
            }

            private void RenderRound()
            {
                var stats = tournament.Stats;
                bool over = tournament.Phase == RoundPhase.Result;
                string status = over ? (tournament.Winner == 'X' ? "Победа!" : tournament.Winner == 'O' ? "Поражение" : "Ничья")
                    : tournament.Phase == RoundPhase.Player ? "Ваш ход · X" : "Компьютер · O";
                turnLabel.ShowTurn("№" + (stats.Games + (over ? 0 : 1)) + "   " + status, tournament.Phase);
                score.Text = String.Format("В {0}    Н {1}    П {2}", stats.Wins, stats.Draws, stats.Losses);
                PaintBoard(tournamentBoard, tournament.Cells, TicTacToe.WinningLine(tournament.Cells));
                tournamentBoard.IsHitTestVisible = tournament.Phase == RoundPhase.Player;
            }

            private TournamentStats SaveTournament()
            {
                timer.Stop();
                tournamentClock.Stop();
                var stats = tournament.Stats;
                tournament = null;
                if (stats.Games > 0)
                {
                    history.Record(stats);
                    panel.SaveWidgets();
                }
                return stats;
            }

            private void FinishTournament()
            {
                if (tournament == null) return;
                var stats = SaveTournament();
                PlayCue(GameCue.Finish);
                var page = RowGrid(36, 28, 68, 30, 30, 30, 40, 46);
                Add(page, Center("Итоги турнира", 19, "Text"), 0);
                Add(page, Center(stats.Difficulty + "    ·    Партий сыграно · " + stats.Games, 13, "Muted"), 1);
                var counts = new UniformGrid { Rows = 1 };
                counts.Children.Add(Counter("Победы", stats.Wins, "Accent"));
                counts.Children.Add(Counter("Ничьи", stats.Draws, "Text"));
                counts.Children.Add(Counter("Поражения", stats.Losses, "Danger"));
                Add(page, counts, 2);
                if (stats.Games > 0)
                {
                    Add(page, Metric("Партия в среднем", Seconds(stats.GameSeconds)), 3);
                    Add(page, Metric("Ваш ход в среднем", Seconds(stats.MoveSeconds)), 4);
                    Add(page, Metric("Доля поражений", stats.LossPercent.ToString("0.#") + " %"), 5);
                    Add(page, Metric("Рейтинг турнира", stats.Rating.ToString("0.#") + " / 100"), 6);
                }
                else
                {
                    var empty = Instructions("Нет завершённых партий.\nРейтинг не изменился.");
                    Grid.SetRowSpan(empty, 4);
                    Add(page, empty, 3);
                }
                Add(page, Pair(GameButton("Прогресс", ShowProgress), GameButton("К турниру", TournamentSetup, true)), 7);
                crossesPage.Content = page;
            }

            private static string Seconds(double value)
            {
                return value.ToString("0.00") + " с";
            }

            private static StackPanel Counter(string title, int count, string color)
            {
                var block = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                block.Children.Add(Center(count.ToString(), 23, color));
                block.Children.Add(Center(title, 12, "Muted"));
                return block;
            }

            private static Grid Metric(string title, string value)
            {
                var row = Columns(double.NaN, 84);
                Add(row, Label(title, 13, "Text"), 0);
                var number = Label(value, 14, "Text", FontWeights.SemiBold);
                number.HorizontalAlignment = HorizontalAlignment.Right;
                Add(row, number, 0, 1);
                return row;
            }

            private void ShowProgress()
            {
                ShowProgressChart(0);
            }

            private void ShowProgressChart(int metric)
            {
                var page = RowGrid(32, 21, 21, 37, 61, 24, 23, 23, 23, 43);
                if (history.Count == 0)
                {
                    Add(page, Center("Общий рейтинг", 16, "Text"), 0);
                    var help = Instructions("Завершите хотя бы одну партию\nв турнире, чтобы увидеть статистику.");
                    Grid.SetRowSpan(help, 8);
                    Add(page, help, 1);
                }
                else
                {
                    var heading = Columns(double.NaN, 90);
                    Add(heading, Label("Общий рейтинг", 16, "Text", FontWeights.SemiBold), 0);
                    Add(heading, Center(history.Total.Rating.ToString("0.#") + " / 100", 17, "Accent"), 0, 1);
                    Add(page, heading, 0);
                    Add(page, Center("Турниров · " + history.Count + "     Партий · " + history.Total.Games, 12, "Muted"), 1);
                    Add(page, Center("Победа · 100     Ничья · 50     Проигрыш · 0", 11, "Muted"), 2);
                    var tabs = new UniformGrid { Rows = 1 };
                    string[] names = { "Рейтинг", "Поражения", "Ваш ход" };
                    for (int i = 0; i < names.Length; i++)
                    {
                        int index = i;
                        var tab = GameButton(names[i], () => ShowProgressChart(index), index == metric);
                        tab.Margin = new Thickness(1, 0, 1, 0);
                        tab.FontSize = 12;
                        tab.Height = 26;
                        tabs.Children.Add(tab);
                    }
                    Add(page, tabs, 3);
                    var plot = RowGrid(18, 43);
                    var latest = history.Recent.Last();
                    string value = metric == 0 ? latest.Rating.ToString("0.#") :
                        metric == 1 ? latest.LossPercent.ToString("0.#") + " %" : Seconds(latest.MoveSeconds);
                    Add(plot, Center("Последний турнир · " + value, 12, "Text"), 0);
                    double scale = metric == 2 ? Math.Max(0.01, history.Recent.Max(r => r.MoveSeconds)) : 100;
                    var chart = new UniformGrid { Rows = 1, Columns = 10, VerticalAlignment = VerticalAlignment.Bottom };
                    foreach (var item in history.Recent)
                    {
                        double number = metric == 0 ? item.Rating : metric == 1 ? item.LossPercent : item.MoveSeconds;
                        var bar = new Border { Height = 3 + 36 * number / scale, CornerRadius = new CornerRadius(3),
                            Margin = new Thickness(3, 0, 3, 0), VerticalAlignment = VerticalAlignment.Bottom,
                            ToolTip = String.Format("{0}\nРейтинг · {1:0.#}\nПобеды · {2}    Ничьи · {3}    Поражения · {4} ({5:0.#} %)\nВаш ход · {6}",
                                item.Date + "   " + (item.Difficulty ?? "Обычный"), item.Rating, item.Wins, item.Draws, item.Losses, item.LossPercent, Seconds(item.MoveSeconds)) };
                        bar.SetResourceReference(Border.BackgroundProperty, item == latest ? "Accent" : "Muted");
                        chart.Children.Add(new Border { Background = System.Windows.Media.Brushes.Transparent,
                            ToolTip = bar.ToolTip, Child = bar, Height = 43 });
                    }
                    Add(plot, chart, 1);
                    Add(page, plot, 4);
                    var previous = history.Recent.Count < 2 ? null : history.Recent[history.Recent.Count - 2];
                    Add(page, Comparison("Турнир", "Прошлый", "Последний", "Muted"), 5);
                    Add(page, Comparison("Поражения", previous == null ? "—" : previous.LossPercent.ToString("0.#") + " %",
                        latest.LossPercent.ToString("0.#") + " %", "Text"), 6);
                    Add(page, Comparison("Ваш ход", previous == null ? "—" : Seconds(previous.MoveSeconds),
                        Seconds(latest.MoveSeconds), "Text"), 7);
                    Add(page, Comparison("Партия", previous == null ? "—" : Seconds(previous.GameSeconds),
                        Seconds(latest.GameSeconds), "Text"), 8);
                }
                Add(page, GameButton("К турниру", TournamentSetup), 9);
                crossesPage.Content = page;
            }

            private static Grid Comparison(string label, string previous, string current, string color)
            {
                var row = Columns(86, 72, double.NaN);
                Add(row, Label(label, 12, color), 0);
                Add(row, Center(previous, 12, color), 0, 1);
                Add(row, Center(current, 12, color), 0, 2);
                return row;
            }
        }
    }
}

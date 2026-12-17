using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Vors
{
    // Adapted from Krish Lalwani's fifteen_puzzle.js (MIT, see THIRD-PARTY-NOTICES.txt).
    internal sealed class Fifteen
    {
        private readonly Random random = new Random();
        internal readonly int[] Tiles = new int[16];
        private int empty;
        internal int Moves { get; private set; }
        internal bool Solved { get { return Tiles.Select((n, i) => n == (i + 1) % 16).All(correct => correct); } }

        internal void Shuffle()
        {
            for (int i = 0; i < 16; ++i) Tiles[i] = (i + 1) % 16;
            empty = 15;
            int previous = -1;
            // Start solved and make only legal moves, without immediately undoing one.
            for (int i = 0; i < 120 || Solved; ++i)
            {
                int next;
                do
                {
                    int delta = random.Next(2) == 0 ? 1 : 4;
                    next = empty + (random.Next(2) == 0 ? delta : -delta);
                } while (next < 0 || next >= 16 || next == previous ||
                    (next / 4 != empty / 4 && next % 4 != empty % 4));
                previous = empty;
                Slide(next);
            }
            Moves = 0;
        }

        internal bool Slide(int index)
        {
            if (index == empty || (index / 4 != empty / 4 && index % 4 != empty % 4)) return false;
            int step = Math.Sign(index - empty) * (index / 4 == empty / 4 ? 1 : 4);
            while (empty != index)
            {
                Tiles[empty] = Tiles[empty + step];
                empty += step;
            }
            Tiles[empty] = 0;
            Moves++;
            return true;
        }
    }

    internal enum CrossesLevel { Hard, Normal, Easy }

    // Adapted from Anderson Pereira dos Santos' game.js (MIT, see THIRD-PARTY-NOTICES.txt).
    internal static class TicTacToe
    {
        private static readonly int[][] Lines =
        {
            new[] {0,1,2}, new[] {3,4,5}, new[] {6,7,8},
            new[] {0,3,6}, new[] {1,4,7}, new[] {2,5,8},
            new[] {0,4,8}, new[] {2,4,6}
        };

        internal static int[] WinningLine(char[] cells)
        {
            foreach (var line in Lines)
                if (cells[line[0]] != 0 && cells[line[0]] == cells[line[1]] && cells[line[1]] == cells[line[2]])
                    return line;
            return null;
        }

        internal static int ComputerMove(char[] cells, CrossesLevel level, Random random)
        {
            if (level == CrossesLevel.Easy || (level == CrossesLevel.Normal && random.Next(4) == 0))
            {
                var empty = Enumerable.Range(0, 9).Where(i => cells[i] == 0).ToArray();
                return empty.Length == 0 ? -1 : empty[random.Next(empty.Length)];
            }
            // Opening in the centre guarantees at least a draw and skips a full empty-board search.
            if (cells.All(c => c == 0)) return 4;
            int move;
            MiniMax(cells, true, 0, out move);
            return move;
        }

        internal static int MiniMax(char[] cells, bool computer, int depth, out int move)
        {
            move = -1;
            var line = WinningLine(cells);
            if (line != null) return cells[line[0]] == 'O' ? 10 - depth : depth - 10;
            int best = computer ? -100 : 100;
            for (int i = 0; i < cells.Length; i++)
            {
                if (cells[i] != 0) continue;
                cells[i] = computer ? 'O' : 'X';
                int ignored;
                int score = MiniMax(cells, !computer, depth + 1, out ignored);
                cells[i] = (char)0;
                if (computer ? score > best : score < best)
                {
                    best = score;
                    move = i;
                }
            }
            return move < 0 ? 0 : best;
        }
    }

    internal partial class MainWindow
    {
        private sealed partial class WidgetWindow
        {
            private static UniformGrid Board(int size, Action<int> play)
            {
                var grid = new UniformGrid { Columns = size, Rows = size, Height = 238 };
                for (int i = 0; i < size * size; ++i)
                {
                    int index = i;
                    var cell = MakeButton("Клетка " + (i + 1), () => play(index));
                    cell.Padding = new Thickness(0);
                    cell.Margin = new Thickness(2);
                    cell.FontSize = size == 4 ? 21 : 35;
                    grid.Children.Add(cell);
                }
                return grid;
            }

            private FrameworkElement Puzzle()
            {
                var game = new Fifteen();
                HasTemporaryData = () => !game.Solved && game.Moves > 0;
                var status = Label("", 13, "Text", FontWeights.SemiBold);
                var layout = RowGrid(240, 40);
                var actions = Columns(double.NaN, 122);
                Action render = null;
                var grid = Board(4, i => { if (!game.Solved && game.Slide(i)) render(); });
                render = () =>
                {
                    for (int i = 0; i < 16; ++i)
                    {
                        var button = (Button)grid.Children[i];
                        button.Visibility = game.Tiles[i] == 0 ? Visibility.Hidden : Visibility.Visible;
                        button.Content = game.Tiles[i];
                        button.SetResourceReference(Control.BackgroundProperty, game.Tiles[i] == i + 1 ? "AccentDark" : "Control");
                    }
                    status.Text = (game.Solved ? "Готово! · " : "Ходов · ") + game.Moves;
                };
                Action reset = () => { game.Shuffle(); render(); };
                Add(layout, grid, 0);
                Add(actions, status, 0);
                Add(actions, MakeButton("Перемешать", reset, 30), 0, 1);
                Add(layout, actions, 1);
                reset();
                return layout;
            }

            private Action resetClassic;

            private FrameworkElement ClassicGame()
            {
                var cells = new char[9];
                var status = new TurnBadge();
                var layout = RowGrid(31, 240, 37);
                var actions = Columns(double.NaN, 74, 5, 76);
                var together = MakeCheckBox("Вдвоём");
                var reply = new DispatcherTimer();
                Closed += (s, e) => reply.Stop();
                bool over = false;
                HasTemporaryData = () => tournament != null || (!over && cells.Any(mark => mark != 0));
                char turn = 'X';
                Action<bool> render = null;
                var grid = Board(3, i =>
                {
                    if (over || reply.IsEnabled || cells[i] != 0) return;
                    cells[i] = turn;
                    turn = turn == 'X' ? 'O' : 'X';
                    render(true);
                    if (!over && together.IsChecked != true)
                    {
                        reply.Interval = TimeSpan.FromMilliseconds(panel.widgetSettings.CrossesDelayMs);
                        reply.Start();
                    }
                });
                reply.Tick += (s, e) =>
                {
                    reply.Stop();
                    cells[ChooseComputerMove(cells)] = 'O';
                    turn = 'X';
                    render(crossesPage.Content == classic);
                };
                render = sound =>
                {
                    var line = TicTacToe.WinningLine(cells);
                    over = line != null || !cells.Contains((char)0);
                    bool two = together.IsChecked == true;
                    var phase = over ? RoundPhase.Result : turn == 'X' ? RoundPhase.Player : RoundPhase.Computer;
                    status.ShowTurn(line != null ? "Победа · " + cells[line[0]] : over ? "Ничья" :
                        two ? "Ход · " + turn : turn == 'X' ? "Ваш ход · X" : "Компьютер · O", phase);
                    grid.IsHitTestVisible = !over && (two || turn == 'X');
                    PaintBoard(grid, cells, line);
                    if (sound) PlayCue(!over ? (turn == 'O' ? GameCue.Move : GameCue.Reply) : line == null ?
                        GameCue.Draw : two || cells[line[0]] == 'X' ? GameCue.Win : GameCue.Loss);
                };
                resetClassic = () => { reply.Stop(); Array.Clear(cells, 0, 9); turn = 'X'; render(false); };
                together.Click += (s, e) => resetClassic();
                var heading = Columns(86, double.NaN, 26);
                Add(heading, status, 0, 1);
                Add(heading, SoundButton(), 0, 2);
                var options = GameButton("Сложность и скорость", () => GameOptions(false));
                options.Loaded += (s, e) => options.Content = ActionContent("Settings", LevelTitle, "Muted");
                options.ToolTip = "Сложность и скорость";
                options.FontSize = 12;
                options.Height = 25;
                options.Background = Brushes.Transparent;
                Add(heading, options, 0);
                Add(layout, heading, 0);
                Add(layout, grid, 1);
                Add(actions, together, 0);
                Add(actions, GameButton("Заново", resetClassic), 0, 1);
                Add(actions, GameButton("Турнир", TournamentSetup, true), 0, 3);
                Add(layout, actions, 2);
                resetClassic();
                return layout;
            }

            private void PaintBoard(UniformGrid grid, char[] cells, int[] line)
            {
                for (int i = 0; i < cells.Length; ++i)
                {
                    var button = (Button)grid.Children[i];
                    string mark = cells[i] == 0 ? "" : cells[i].ToString();
                    if (mark != "" && (string)button.Content != mark && SystemParameters.ClientAreaAnimation)
                    {
                        var duration = TimeSpan.FromMilliseconds(Math.Min(160, panel.widgetSettings.CrossesDelayMs * 0.8));
                        var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };
                        var scale = new ScaleTransform();
                        button.RenderTransformOrigin = new Point(0.5, 0.5);
                        button.RenderTransform = scale;
                        var pop = new DoubleAnimation(0.9, 1, duration) { EasingFunction = ease, FillBehavior = FillBehavior.Stop };
                        scale.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
                        scale.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
                        button.BeginAnimation(OpacityProperty, new DoubleAnimation(0.55, 1, duration)
                            { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
                    }
                    button.Content = mark;
                    AutomationProperties.SetItemStatus(button, mark == "" ? "Свободно" : mark);
                    bool win = line != null && line.Contains(i);
                    button.SetResourceReference(Control.ForegroundProperty, win ? "AccentText" : cells[i] == 'X' ? "Accent" : "Text");
                    button.SetResourceReference(Control.BackgroundProperty, win ? "Accent" : "Control");
                }
            }
        }
    }
}

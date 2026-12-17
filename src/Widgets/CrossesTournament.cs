using System;
using System.Collections.Generic;
using System.Linq;

namespace Vors
{
    internal sealed class TournamentStats
    {
        public int Wins { get; set; }
        public int Draws { get; set; }
        public int Losses { get; set; }
        public int Moves { get; set; }
        public long ThinkingMs { get; set; }
        public long PlayingMs { get; set; }
        public string Date { get; set; }
        public string Difficulty { get; set; }

        internal int Games { get { return Wins + Draws + Losses; } }
        internal double Rating { get { return (100.0 * Wins + 50.0 * Draws) / Math.Max(1, Games); } }
        internal double LossPercent { get { return 100.0 * Losses / Math.Max(1, Games); } }
        internal double MoveSeconds { get { return ThinkingMs / 1000.0 / Math.Max(1, Moves); } }
        internal double GameSeconds { get { return PlayingMs / 1000.0 / Math.Max(1, Games); } }

        internal void Add(TournamentStats other)
        {
            Wins += other.Wins;
            Draws += other.Draws;
            Losses += other.Losses;
            Moves += other.Moves;
            ThinkingMs += other.ThinkingMs;
            PlayingMs += other.PlayingMs;
        }
    }

    internal sealed class TournamentHistory
    {
        public int Count { get; set; }
        public TournamentStats Total { get; set; }
        public List<TournamentStats> Recent { get; set; }

        public TournamentHistory()
        {
            Total = new TournamentStats();
            Recent = new List<TournamentStats>();
        }

        internal void Record(TournamentStats result)
        {
            if (result.Games == 0) return;
            result.Date = DateTime.Now.ToString("dd.MM.yyyy HH:mm");
            Count++;
            Total.Add(result);
            Recent.Add(result);
            if (Recent.Count > 10) Recent.RemoveAt(0);
        }
    }

    internal enum RoundPhase { Player, Computer, Result, Finished }

    internal sealed class CrossesTournament
    {
        internal readonly char[] Cells = new char[9];
        internal readonly TournamentStats Stats = new TournamentStats();
        internal readonly long DurationMs;
        internal RoundPhase Phase { get; private set; }
        internal char Winner { get; private set; }

        private readonly Func<char[], int> chooseMove;
        private readonly int delayMs;
        private long roundStart, turnStart, thinking;
        private int moves;

        internal CrossesTournament(int seconds, int delayMs, Func<char[], int> chooseMove)
        {
            DurationMs = seconds * 1000L;
            this.delayMs = delayMs;
            this.chooseMove = chooseMove;
            Phase = RoundPhase.Player;
        }

        // All timestamps are elapsed milliseconds from the same monotonic clock.
        internal bool Advance(long now, int cell = -1)
        {
            if (Phase == RoundPhase.Finished) return false;
            if (now >= DurationMs)
            {
                Phase = RoundPhase.Finished;
                return true;
            }
            if (Phase == RoundPhase.Result)
            {
                if (now - turnStart < 450) return false;
                Array.Clear(Cells, 0, Cells.Length);
                Winner = (char)0;
                roundStart = turnStart = now;
                thinking = moves = 0;
                Phase = Stats.Games % 2 == 0 ? RoundPhase.Player : RoundPhase.Computer;
                return true;
            }
            if (Phase == RoundPhase.Player)
            {
                if (cell < 0 || cell >= Cells.Length || Cells[cell] != 0) return false;
                thinking += now - turnStart;
                moves++;
                Cells[cell] = 'X';
                Phase = RoundPhase.Computer;
            }
            else
            {
                if (now - turnStart < delayMs) return false;
                Cells[chooseMove(Cells)] = 'O';
                Phase = RoundPhase.Player;
            }
            turnStart = now;
            var line = TicTacToe.WinningLine(Cells);
            if (line == null && Cells.Contains((char)0)) return true;

            // Commit the entire round together. A partial board never skews the averages.
            Winner = line == null ? (char)0 : Cells[line[0]];
            if (Winner == 'X') Stats.Wins++;
            else if (Winner == 'O') Stats.Losses++;
            else Stats.Draws++;
            Stats.Moves += moves;
            Stats.ThinkingMs += thinking;
            Stats.PlayingMs += now - roundStart;
            Phase = RoundPhase.Result;
            return true;
        }
    }
}

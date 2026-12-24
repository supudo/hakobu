namespace Hakobu.Core.Tests;

using System.Diagnostics;
using Hakobu.Core;
using Xunit.Abstractions;

// Reverse mode: a solved level played backwards, pulling the boxes from the goals to the targets (their start squares).
public class ReverseModeTests(ITestOutputHelper output) {
    // A box two squares from its goal in an open room; the normal solution pushes it right twice.
    private static Level RoomReversed => TestLevels.Map("######|#    #|#@$ .#|#    #|######").Reversed("RR")!;

    [Fact]
    public void The_reverse_start_has_the_boxes_on_the_goals_and_the_player_where_the_solution_ends() {
        var level = TestLevels.Microban5;
        var reversed = level.Reversed(TestLevels.Microban5Solution)!;
        var end = new GameState(level);
        end.Replay(TestLevels.Microban5Solution);
        Assert.True(end.IsSolved);

        Assert.True(reversed.IsReverse);
        Assert.Same(level, reversed.Original);
        Assert.True(reversed.StartBoxes.ToHashSet().SetEquals(level.Goals));
        Assert.True(reversed.Goals.SetEquals(level.StartBoxes));
        Assert.Equal(end.Player, reversed.Start);
        Assert.Equal(level.Start, reversed.ReturnSquare);
        Assert.True(reversed.Floor.SetEquals(level.Floor));

        var game = new GameState(reversed);
        Assert.False(game.IsSolved);
        Assert.Equal(0, game.Pulls);
        Assert.Equal(-1, game.Grabbed);
    }

    [Fact]
    public void A_level_without_a_solution_has_no_reverse() {
        Assert.Null(TestLevels.Map("#####|#@$.#|#####").Reversed());
        Assert.Null(TestLevels.Map("#####|#@$.#|#####").Reversed("L"));
        Assert.Null(RoomReversed.Reversed("RR"));
    }

    [Fact]
    public void A_pull_moves_the_box_into_the_square_the_player_left_and_undo_takes_it_back() {
        var game = new GameState(RoomReversed);
        Assert.Equal(new Pos(2, 3), game.Player);
        Assert.True(game.Grab(Dir.Right));
        Assert.Equal(Dir.Right, game.GrabDir);

        var r = game.Move(Dir.Left);
        Assert.Equal(MoveKind.Pull, r.Kind);
        Assert.Equal(new Pos(2, 4), r.BoxFrom);
        Assert.Equal(new Pos(2, 3), r.BoxTo);
        Assert.True(r.BoxLeftGoal is false);
        Assert.Equal(new Pos(2, 2), game.Player);
        Assert.Equal(new Pos(2, 3), game.Boxes[0]);
        Assert.Equal(1, game.Pulls);
        Assert.Equal(1, game.Moves);
        Assert.Equal(Dir.Right, game.Facing);   // the player faces the box it pulls
        Assert.Equal(0, game.Grabbed);           // the grab stays after a pull
        Assert.Equal("L", game.Lurd());

        var u = game.Undo()!;
        Assert.Equal(MoveKind.Pull, u.Kind);
        Assert.True(u.IsUndo);
        Assert.Equal(new Pos(2, 4), game.Boxes[0]);
        Assert.Equal(new Pos(2, 3), game.Player);
        Assert.Equal(0, game.Pulls);
        Assert.Equal(0, game.Grabbed);

        var again = game.Redo()!;
        Assert.Equal(MoveKind.Pull, again.Kind);
        Assert.Equal(new Pos(2, 3), game.Boxes[0]);
    }

    [Fact]
    public void A_pull_into_a_wall_or_a_box_is_blocked_and_not_counted() {
        // A corridor: after one pull the player has the wall behind it.
        var game = new GameState(TestLevels.Map("#####|#@$.#|#####").Reversed("R")!);
        Assert.True(game.Grab(Dir.Right));
        Assert.Equal(MoveKind.Pull, game.Move(Dir.Left).Kind);
        var r = game.Move(Dir.Left);
        Assert.Equal(MoveKind.Blocked, r.Kind);
        Assert.True(r.PullBlocked);
        Assert.False(r.BlockedByBox);
        Assert.Equal(1, game.Moves);
        Assert.Equal(1, game.Pulls);

        // A box on each side: the box behind the player blocks the pull.
        var normal = TestLevels.Map("#######|#.@$$.#|#######");
        var two = new GameState(new Level("#######|#$@$..#|#######".Split('|')) { Original = normal });
        Assert.True(two.Grab(Dir.Right));
        var b = two.Move(Dir.Left);
        Assert.Equal(MoveKind.Blocked, b.Kind);
        Assert.True(b.PullBlocked);
        Assert.True(b.BlockedByBox);
        Assert.Equal(0, two.Moves);
    }

    [Fact]
    public void Without_a_grab_every_step_walks_and_a_step_aside_lets_go() {
        var game = new GameState(RoomReversed);
        var walk = game.Move(Dir.Left);
        Assert.Equal(MoveKind.Walk, walk.Kind);
        Assert.Equal(new Pos(2, 4), game.Boxes[0]);
        Assert.Equal(0, game.Pulls);
        // A step into a box never pushes it.
        Assert.Equal(MoveKind.Walk, game.Move(Dir.Right).Kind);
        Assert.Equal(MoveKind.Blocked, game.Move(Dir.Right).Kind);
        Assert.Equal(new Pos(2, 4), game.Boxes[0]);

        Assert.True(game.Grab(Dir.Right));
        Assert.Equal(MoveKind.Walk, game.Move(Dir.Up).Kind);
        Assert.Equal(-1, game.Grabbed);
        // Undo of the walk gives the grab back.
        game.Undo();
        Assert.Equal(0, game.Grabbed);
        Assert.Equal(Dir.Right, game.Facing);

        // MoveAs walks away from a grabbed box without pulling it.
        Assert.Equal(MoveKind.Walk, game.MoveAs(Dir.Left, pull: false).Kind);
        Assert.Equal(new Pos(2, 4), game.Boxes[0]);
        Assert.Equal(-1, game.Grabbed);
    }

    [Fact]
    public void Solved_needs_every_box_on_a_target_and_the_start_square_reachable() {
        var game = new GameState(RoomReversed);
        game.Grab(Dir.Right);
        game.Move(Dir.Left);
        Assert.False(game.IsSolved);
        var r = game.Move(Dir.Left);
        Assert.True(r.BoxLandedOnGoal);
        Assert.True(r.Solved);
        Assert.True(game.IsSolved);
        Assert.Equal(MoveKind.Blocked, game.Move(Dir.Up).Kind);
    }

    [Fact]
    public void Every_box_home_with_the_start_square_shut_off_is_not_solved() {
        // The start square is in a room whose only way out is the first box's start square. Pulling that box into the
        // room and out again (while the other box is still away) leaves the player outside: the box shuts the way back.
        var level = TestLevels.Map("##########|#   $  . #|#   #    #|#  @# $. #|#   #    #|##########");
        var solution = Solver.Solve(new GameState(level));
        Assert.NotNull(solution);
        var game = new GameState(level.Reversed(solution)!);
        var found = Search(game, g => g.AllBoxesHome && !g.ReturnReachable);
        Assert.NotNull(found);
        var check = new GameState(game.Level);
        check.Replay(found);
        Assert.True(check.AllBoxesHome);
        Assert.False(check.ReturnReachable);
        Assert.False(check.IsSolved);
        Assert.Equal(level.Start, check.Level.ReturnSquare);
    }

    // Breadth-first over reverse moves (walks and pulls) for a position that matches; its LURD from the start, or null.
    private static string? Search(GameState start, Func<GameState, bool> match) {
        var seen = new HashSet<string>();
        var queue = new Queue<string>();
        queue.Enqueue("");
        while (queue.Count > 0 && seen.Count < 20000) {
            var lurd = queue.Dequeue();
            foreach (var d in DirExtensions.All) {
                foreach (bool pull in new[] { false, true }) {
                    var g = new GameState(start.Level);
                    g.Replay(lurd);
                    var r = g.MoveAs(d, pull);
                    if (r.Kind == MoveKind.Blocked || r.IsPull != pull) {
                        continue;
                    }
                    var next = lurd + d.ToLurd(pull);
                    if (!seen.Add(Key(g))) {
                        continue;
                    }
                    if (match(g)) {
                        return next;
                    }
                    if (!g.IsSolved) {
                        queue.Enqueue(next);
                    }
                }
            }
        }
        return null;
    }

    private static string Key(GameState g) => $"{g.Player}|{string.Join(",", g.Boxes.OrderBy(p => p.R).ThenBy(p => p.C))}";

    [Fact]
    public void Restart_keeps_the_attempt_and_undo_brings_it_back_with_the_grab() {
        var game = new GameState(RoomReversed);
        game.Grab(Dir.Right);
        game.Move(Dir.Left);
        game.Restart();
        Assert.Equal(0, game.Moves);
        Assert.Equal(-1, game.Grabbed);
        Assert.Equal(new Pos(2, 4), game.Boxes[0]);
        Assert.True(game.UndoRestoresAttempt);

        var r = game.Undo()!;
        Assert.Equal(MoveKind.Restore, r.Kind);
        Assert.Equal(1, game.Pulls);
        Assert.Equal(new Pos(2, 3), game.Boxes[0]);
        Assert.Equal(0, game.Grabbed);
        Assert.Equal("L", game.Lurd());
        // Still holding the box: the next step away pulls it onto its target.
        Assert.True(game.Move(Dir.Left).Solved);
    }

    // The moves of a reverse game, reversed with their directions flipped, solve the normal level.
    [Fact]
    public void A_reverse_games_lurd_reversed_solves_the_normal_level() {
        var level = TestLevels.Microban5;
        var game = new GameState(level.Reversed(TestLevels.Microban5Solution)!);
        var lurd = Solver.Solve(game);
        Assert.NotNull(lurd);
        Assert.Equal(lurd.Length, game.Replay(lurd));
        Assert.True(game.IsSolved);

        var normal = new GameState(level);
        var back = ReverseMode.ReverseLurd(game.Lurd());
        Assert.Equal(back.Length, normal.Replay(back));
        Assert.True(normal.IsSolved);
        Assert.Equal(game.Pulls, normal.Pushes);
    }

    [Fact]
    public void The_stored_solution_reversed_solves_the_reverse_level() {
        var reversed = TestLevels.Microban5.Reversed(TestLevels.Microban5Solution)!;
        Assert.Equal(ReverseMode.ReverseLurd(TestLevels.Microban5Solution), reversed.Solution);
        var game = new GameState(reversed);
        Assert.Equal(reversed.Solution!.Length, game.Replay(reversed.Solution));
        Assert.True(game.IsSolved);
    }

    [Fact]
    public void The_hint_follows_the_stored_path_as_the_next_pull() {
        var reversed = TestLevels.Microban5.Reversed(TestLevels.Microban5Solution)!;
        var game = new GameState(reversed);
        var hint = Hints.NextPush(game, reversed.Solution);
        Assert.NotNull(hint);
        Assert.True(hint.Pull);
        Assert.True(game.HasBox(hint.Box));
        Assert.Equal(hint.Box.Step(hint.Dir), hint.Stand);
        Assert.Equal(hint.Stand, hint.Target);

        // Follow it: walk to the square, grab, pull; the next hint carries on until solved.
        for (int i = 0; i < 50 && !game.IsSolved; i++) {
            hint = Hints.NextPush(game, reversed.Solution);
            Assert.NotNull(hint);
            foreach (var d in game.PathTo(hint.Stand)!) {
                game.MoveAs(d, pull: false);
            }
            Assert.True(game.Grab(hint.Dir.Opposite()));
            Assert.Equal(MoveKind.Pull, game.Move(hint.Dir).Kind);
        }
        Assert.True(game.IsSolved);
        Assert.Equal(TestLevels.Microban5Solution.Count(char.IsUpper), game.Pulls);
    }

    [Fact]
    public void The_hint_counts_pulls_in_a_row() {
        var game = new GameState(RoomReversed);
        var hint = Hints.NextPush(game, game.Level.Solution)!;
        Assert.Equal(new Pos(2, 4), hint.Box);
        Assert.Equal(Dir.Left, hint.Dir);
        Assert.Equal(2, hint.Steps);
        Assert.Equal(new Pos(2, 2), hint.PlayerEnd);
    }

    [Fact]
    public void Tap_to_pull_shows_the_line_and_plans_the_walk_and_the_pulls() {
        var game = new GameState(RoomReversed);
        game.Move(Dir.Up);   // away from the box
        var line = game.PullLine(0);
        // Left along the row: two squares (the player needs one more behind the box). Not up or down: the player
        // would step into the wall.
        Assert.Equal(2, line.Count);
        Assert.Equal(Dir.Left, line[new Pos(2, 3)]);
        Assert.Equal(Dir.Left, line[new Pos(2, 2)]);
        Assert.False(line.ContainsKey(new Pos(1, 4)));

        var plan = game.PlanPull(0, new Pos(2, 2))!;
        Assert.Equal(Dir.Left, plan.Dir);
        Assert.Equal(2, plan.Pulls);
        foreach (var d in plan.Walk) {
            game.MoveAs(d, pull: false);
        }
        game.Grab(plan.Dir.Opposite());
        for (int i = 0; i < plan.Pulls; i++) {
            game.Move(plan.Dir);
        }
        Assert.True(game.IsSolved);
        Assert.Null(game.PlanPull(0, new Pos(3, 3)));
    }

    [Fact]
    public void A_box_no_pull_can_bring_to_a_target_is_stuck() {
        // Two rows: a box in the top row can never be pulled down (the player would step into the wall below), and the
        // target is in the bottom row.
        var game = new GameState(TestLevels.Map("#######|#     #|#@$  .#|#######").Reversed("RRR")!);
        var dead = Solver.DeadSquares(game.Level);
        for (int c = 1; c <= 5; c++) {
            Assert.Contains(new Pos(1, c), dead);
        }
        Assert.DoesNotContain(new Pos(2, 2), dead);
        Assert.DoesNotContain(new Pos(2, 5), dead);
        Assert.Empty(game.StuckBoxes());
    }

    // The fewest pulls of a reverse game equal the level's fewest pushes.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(10)]
    [InlineData(20)]
    public void The_pull_search_finds_the_fewest_pulls_on_microban(int number) {
        var level = TestLevels.Pack("MicrobanSolved.skbn")[number - 1];
        var normal = Solver.SolvePushes(new GameState(level));
        Assert.NotNull(normal);
        int pushes = normal.Count;
        if (number == 5) {
            Assert.Equal(6, pushes);
        }
        var solution = Solver.Solve(new GameState(level))!;
        var game = new GameState(level.Reversed(solution)!);
        var pulls = Solver.SolvePushes(game);
        Assert.NotNull(pulls);
        Assert.Equal(pushes, pulls.Count);
    }

    // Every shipped level's reverse start is solved by the pull search within the app's budget, in its fewest pulls
    // (the stored solution's pushes). The few the budget can't solve are listed (the hint shows "no solution" there).
    [Theory]
    [Trait("Category", "Slow")]
    [MemberData(nameof(ParserTests.ShippedPacks), MemberType = typeof(ParserTests))]
    public void Every_shipped_reverse_level_is_solved_by_the_pull_search(string file) {
        var levels = TestLevels.Pack(file);
        var failed = new List<string>();
        var clock = Stopwatch.StartNew();
        foreach (var level in levels) {
            var reversed = level.Reversed();
            Assert.NotNull(reversed);
            var pulls = Solver.SolvePushes(new GameState(reversed));
            if (pulls == null) {
                failed.Add(level.Title);
                continue;
            }
            Assert.Equal(level.Solution!.Count(char.IsUpper), pulls.Count);
        }
        output.WriteLine($"{file}: {levels.Count} levels in {clock.ElapsedMilliseconds} ms; not solved: {string.Join(", ", failed)}");
        var known = KnownUnsolved.GetValueOrDefault(Path.GetFileNameWithoutExtension(file), []);
        Assert.True(failed.All(known.Contains), $"{file}: newly not solved: {string.Join(", ", failed.Except(known))}");
    }

    // The reverse starts the pull search can't solve within 200,000 states (2026-12-24). The hint follows the stored
    // path there; off it, it says there is no solution from here, as the normal game does when the solver gives up.
    private static readonly Dictionary<string, string[]> KnownUnsolved = new() {
        ["Tsuki"] = ["Tsuki 64", "Tsuki 70", "Tsuki 71", "Tsuki 75", "Tsuki 78"],
        ["Yoru"] = ["Yoru 18", "Yoru 41", "Yoru 62", "Yoru 65", "Yoru 69", "Yoru 70", "Yoru 75", "Yoru 78"],
        ["Kaze"] = ["Kaze 3", "Kaze 11", "Kaze 17", "Kaze 21", "Kaze 25", "Kaze 30", "Kaze 38", "Kaze 44", "Kaze 47", "Kaze 48",
            "Kaze 55", "Kaze 62", "Kaze 66", "Kaze 72", "Kaze 77", "Kaze 79"],
        ["Oni"] = ["Oni 3", "Oni 5", "Oni 15", "Oni 25", "Oni 26", "Oni 30", "Oni 34", "Oni 35", "Oni 45", "Oni 50", "Oni 51",
            "Oni 64", "Oni 67", "Oni 75", "Oni 78"],
    };
}

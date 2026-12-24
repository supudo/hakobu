namespace Hakobu.Core;

public sealed partial class GameState {
    // Tap to walk: the shortest walk (no pushes) from the player to target,
    // an empty list if the player is already there, or null when the tile cannot be reached.
    public List<Dir>? PathTo(Pos target) => FindPath(Player, target, _boxAt.ContainsKey);

    // Breadth-first search over floor tiles that are not blocked.
    private List<Dir>? FindPath(Pos from, Pos target, Func<Pos, bool> blocked) {
        if (from == target) {
            return [];
        }

        if (Level.IsWall(target) || blocked(target)) {
            return null;
        }

        var prev = new Dictionary<Pos, (Pos from, Dir dir)>();
        var queue = new Queue<Pos>();
        queue.Enqueue(from);
        prev[from] = (from, Dir.Down);
        while (queue.Count > 0) {
            var p = queue.Dequeue();
            foreach (var d in DirExtensions.All) {
                var n = p.Step(d);
                if (Level.IsWall(n) || blocked(n) || prev.ContainsKey(n)) {
                    continue;
                }

                prev[n] = (p, d);
                if (n == target) {
                    var path = new List<Dir>();
                    for (var cur = n; cur != from; cur = prev[cur].from) {
                        path.Add(prev[cur].dir);
                    }

                    path.Reverse();
                    return path;
                }
                queue.Enqueue(n);
            }
        }
        return null;
    }

    // Every tile the player can walk to without pushing, including where the player stands.
    public HashSet<Pos> ReachableTiles() {
        var seen = new HashSet<Pos> { Player };
        var queue = new Queue<Pos>();
        queue.Enqueue(Player);
        while (queue.Count > 0) {
            var p = queue.Dequeue();
            foreach (var d in DirExtensions.All) {
                var n = p.Step(d);
                if (!Level.IsWall(n) && !HasBox(n) && seen.Add(n)) {
                    queue.Enqueue(n);
                }
            }
        }
        return seen;
    }

    // Tap to push: the full move list (walks and pushes) that brings box boxIndex to
    // target while the other boxes stay put. Searches by number of pushes, so the plan with
    // the fewest pushes wins. Returns null when there is no plan within maxStates states.
    public List<Dir>? PlanPush(int boxIndex, Pos target, int maxStates = 20000) {
        if (boxIndex < 0 || boxIndex >= _boxes.Length) {
            return null;
        }

        var box0 = _boxes[boxIndex];
        if (box0 == target) {
            return [];
        }

        if (Level.IsWall(target)) {
            return null;
        }

        int other = BoxAt(target);
        if (other >= 0 && other != boxIndex) {
            return null;
        }

        bool IsOther(Pos p) => _boxAt.TryGetValue(p, out int i) && i != boxIndex;

        // State = (box position, player position). Parent links rebuild the move list at the end.
        var parent = new Dictionary<(Pos box, Pos player), ((Pos box, Pos player) prev, List<Dir> moves)>();
        var start = (box0, Player);
        parent[start] = (start, []);
        var queue = new Queue<(Pos box, Pos player)>();
        queue.Enqueue(start);

        while (queue.Count > 0 && parent.Count < maxStates) {
            var cur = queue.Dequeue();
            foreach (var d in DirExtensions.All) {
                var stand = cur.box.Step(d.Opposite());
                var dest = cur.box.Step(d);
                if (Level.IsWall(dest) || IsOther(dest) || Level.IsWall(stand) || IsOther(stand)) {
                    continue;
                }

                var next = (dest, cur.box);
                if (parent.ContainsKey(next)) {
                    continue;
                }

                var curBox = cur.box;
                var walk = FindPath(cur.player, stand, p => p == curBox || IsOther(p));
                if (walk == null) {
                    continue;
                }

                walk.Add(d);
                parent[next] = (cur, walk);
                if (dest == target) {
                    var chunks = new List<List<Dir>>();
                    for (var s = next; s != start; s = parent[s].prev) {
                        chunks.Add(parent[s].moves);
                    }

                    chunks.Reverse();
                    return chunks.SelectMany(c => c).ToList();
                }
                queue.Enqueue(next);
            }
        }
        return null;
    }

    // Reverse mode, tap to pull: the squares box boxIndex can be pulled to in a straight line, with the direction. A
    // line of k pulls needs the k + 1 squares past the box free (the player steps back over them) and the player able
    // to walk to the first one.
    public Dictionary<Pos, Dir> PullLine(int boxIndex) {
        var line = new Dictionary<Pos, Dir>();
        if (!IsReverse || IsSolved || boxIndex < 0 || boxIndex >= _boxes.Length) {
            return line;
        }

        var box = _boxes[boxIndex];
        var reach = ReachableTiles();
        foreach (var d in DirExtensions.All) {
            var stand = box.Step(d);
            if (!reach.Contains(stand)) {
                continue;
            }
            for (var dest = stand; IsFree(dest.Step(d)); dest = dest.Step(d)) {
                line[dest] = d;
            }
        }
        return line;
    }

    private bool IsFree(Pos p) => !Level.IsWall(p) && !HasBox(p);

    // Reverse mode, tap to pull: how to bring box boxIndex to target (a square of PullLine): the walk to the square
    // beside the box, then Pulls pulls toward Dir. Null when target is not in the line.
    public PullPlan? PlanPull(int boxIndex, Pos target) {
        if (!PullLine(boxIndex).TryGetValue(target, out var d)) {
            return null;
        }

        var box = _boxes[boxIndex];
        var walk = PathTo(box.Step(d));
        if (walk == null) {
            return null;
        }

        int pulls = Math.Abs(target.R - box.R) + Math.Abs(target.C - box.C);
        return new PullPlan(walk, d, pulls);
    }
}

// Tap to pull's plan: walk (no pulls), grab the box behind (opposite Dir), then step Dir Pulls times.
public sealed record PullPlan(IReadOnlyList<Dir> Walk, Dir Dir, int Pulls);

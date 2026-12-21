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
}

namespace Hakobu.Core;

// Finds a solution with the fewest pushes from any position (A* over push states), for hints on levels
// that have no stored solution. Small and medium levels (Microban and the like) take milliseconds; a search
// stops at maxStates or when cancelled and then returns null, as it does when the position can't be solved.
//
// A state is the box squares plus the player's area (the smallest square the player can reach, so walks
// within an area are one state). Pruned: pushes onto dead squares (no goal can be reached from there) and
// pushes that freeze a 2 × 2 block of boxes and walls with a box off its goal.
//
// Reverse mode (a reversed level, GameState.IsReverse): the same search over pulls, to every box on a target with the
// level's start square (Level.ReturnSquare) in the player's area. Dead squares are worked out for pulls (no target can
// be reached from there by pulling); there is no freeze rule (a box in a 2 × 2 block can still be pulled out).
public static class Solver {
    // The full solution in LURD from the current position (walks and pushes), or null.
    public static string? Solve(GameState game, int maxStates = 200_000, CancellationToken cancel = default) {
        var pushes = SolvePushes(game, maxStates, cancel);
        if (pushes == null) {
            return null;
        }

        // Turn the pushes into moves on a copy of the game.
        var sim = new GameState(game.Level);
        sim.Replay(game.Lurd());
        var lurd = new System.Text.StringBuilder();
        foreach (var (box, dir) in pushes) {
            var walk = sim.PathTo(game.IsReverse ? box.Step(dir) : box.Step(dir.Opposite()));
            if (walk == null) {
                return null; // can't happen: the search only pushes from reachable squares
            }
            foreach (var d in walk) {
                sim.MoveAs(d, false);
                lurd.Append(d.ToLurd(false));
            }
            sim.MoveAs(dir, true);
            lurd.Append(dir.ToLurd(true));
        }
        return lurd.ToString();
    }

    // The pushes (box square, direction) of a solution with the fewest pushes, or null. Reverse mode: the pulls (the box
    // square and the direction it moves) with the fewest pulls.
    public static List<(Pos Box, Dir Dir)>? SolvePushes(GameState game, int maxStates = 200_000, CancellationToken cancel = default) {
        if (game.IsSolved) {
            return [];
        }
        var map = MapOf(game.Level);
        bool reverse = game.IsReverse;
        int home = reverse ? map.Index(game.Level.ReturnSquare) : -1;
        var start = game.Boxes.Select(map.Index).Order().ToArray();
        if (start.Any(b => map.Dead[b])) {
            return null;
        }

        var nodes = new List<Node>();
        var seen = new Dictionary<string, int>();
        var open = new PriorityQueue<int, (int F, int H)>();
        var occupied = new bool[map.Count];

        int first = AddNode(nodes, seen, map, occupied, start, map.Index(game.Player), -1, -1, 0);
        open.Enqueue(first, (nodes[first].H, nodes[first].H));

        while (open.Count > 0) {
            if (cancel.IsCancellationRequested || nodes.Count > maxStates) {
                return null;
            }
            int id = open.Dequeue();
            var node = nodes[id];
            if (node.Closed) {
                continue;
            }
            node.Closed = true;
            nodes[id] = node;
            if (!reverse && node.H == 0 && map.AllOnGoals(node.Boxes)) {
                return Path(nodes, map, id);
            }

            foreach (int b in node.Boxes) {
                occupied[b] = true;
            }
            var reach = map.Reach(node.Player, occupied);
            if (reverse) {
                if (node.H == 0 && map.AllOnGoals(node.Boxes) && reach[home]) {
                    return Path(nodes, map, id);
                }
                ExpandPulls(nodes, seen, open, map, occupied, reach, id);
                foreach (int b in node.Boxes) {
                    occupied[b] = false;
                }
                continue;
            }
            for (int i = 0; i < node.Boxes.Length; i++) {
                int b = node.Boxes[i];
                for (int d = 0; d < 4; d++) {
                    int stand = map.Next[b, Opposite(d)];
                    int to = map.Next[b, d];
                    if (stand < 0 || to < 0 || !reach[stand] || occupied[to] || map.Dead[to]) {
                        continue;
                    }
                    occupied[b] = false;
                    occupied[to] = true;
                    bool frozen = map.Freezes(to, occupied);
                    occupied[to] = false;
                    occupied[b] = true;
                    if (frozen) {
                        continue;
                    }

                    var boxes = (int[])node.Boxes.Clone();
                    boxes[i] = to;
                    Array.Sort(boxes);
                    foreach (int x in node.Boxes) {
                        occupied[x] = false;
                    }
                    int child = AddNode(nodes, seen, map, occupied, boxes, b, id, b * 4 + d, node.G + 1);
                    foreach (int x in node.Boxes) {
                        occupied[x] = true;
                    }
                    if (child >= 0) {
                        open.Enqueue(child, (nodes[child].G + nodes[child].H, nodes[child].H));
                    }
                }
            }
            foreach (int b in node.Boxes) {
                occupied[b] = false;
            }
        }
        return null;
    }

    // Reverse mode: every pull from a node. The player stands beside box b on side d (reachable), steps on to the next
    // square (free), and the box follows into the square the player left. occupied holds the node's boxes.
    private static void ExpandPulls(List<Node> nodes, Dictionary<string, int> seen, PriorityQueue<int, (int F, int H)> open,
        Map map, bool[] occupied, bool[] reach, int id) {
        var node = nodes[id];
        for (int i = 0; i < node.Boxes.Length; i++) {
            int b = node.Boxes[i];
            for (int d = 0; d < 4; d++) {
                int stand = map.Next[b, d];
                if (stand < 0 || !reach[stand] || map.Dead[stand]) {
                    continue;
                }
                int to = map.Next[stand, d];
                if (to < 0 || occupied[to]) {
                    continue;
                }

                var boxes = (int[])node.Boxes.Clone();
                boxes[i] = stand;
                Array.Sort(boxes);
                foreach (int x in node.Boxes) {
                    occupied[x] = false;
                }
                int child = AddNode(nodes, seen, map, occupied, boxes, to, id, b * 4 + d, node.G + 1);
                foreach (int x in node.Boxes) {
                    occupied[x] = true;
                }
                if (child >= 0) {
                    open.Enqueue(child, (nodes[child].G + nodes[child].H, nodes[child].H));
                }
            }
        }
    }

    // The squares a box can never leave toward a goal: by pushes, or by pulls toward a target in reverse mode. For the
    // stuck warning (Deadlocks.StuckBoxes).
    public static IReadOnlySet<Pos> DeadSquares(Level level) {
        var map = MapOf(level);
        var dead = new HashSet<Pos>();
        for (int i = 0; i < map.Count; i++) {
            if (map.Dead[i]) {
                dead.Add(map.Tiles[i]);
            }
        }
        return dead;
    }

    // Maps are kept per level: a hint after a hint, or the stuck check after every pull, doesn't build one again.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Level, Map> Maps = new();

    private static Map MapOf(Level level) => Maps.GetValue(level, l => new Map(l));

    private static int Opposite(int d) => d ^ 1;

    private struct Node {
        public int[] Boxes;
        public int Player;   // the smallest square of the player's area
        public int Parent;
        public int Push;     // box square * 4 + direction, -1 for the start
        public int G;
        public int H;
        public bool Closed;
    }

    // Adds a state unless it was seen with as few pushes; returns its node, or -1.
    private static int AddNode(List<Node> nodes, Dictionary<string, int> seen, Map map, bool[] occupied,
        int[] boxes, int player, int parent, int push, int g) {
        foreach (int b in boxes) {
            occupied[b] = true;
        }
        var reach = map.Reach(player, occupied);
        foreach (int b in boxes) {
            occupied[b] = false;
        }
        int area = Array.IndexOf(reach, true);
        var key = new char[boxes.Length + 1];
        for (int i = 0; i < boxes.Length; i++) {
            key[i] = (char)boxes[i];
        }
        key[^1] = (char)area;
        var k = new string(key);
        if (seen.TryGetValue(k, out int old)) {
            if (nodes[old].G <= g) {
                return -1;
            }
            // Found with fewer pushes: a fresh node replaces the old one.
        }
        nodes.Add(new Node { Boxes = boxes, Player = area, Parent = parent, Push = push, G = g, H = map.Estimate(boxes) });
        seen[k] = nodes.Count - 1;
        return nodes.Count - 1;
    }

    private static List<(Pos, Dir)> Path(List<Node> nodes, Map map, int id) {
        var pushes = new List<(Pos, Dir)>();
        for (int i = id; nodes[i].Parent >= 0; i = nodes[i].Parent) {
            int push = nodes[i].Push;
            pushes.Add((map.Tiles[push / 4], Dirs[push % 4]));
        }
        pushes.Reverse();
        return pushes;
    }

    // Directions by index; 0/1 and 2/3 are opposites (d ^ 1).
    private static readonly Dir[] Dirs = [Dir.Up, Dir.Down, Dir.Left, Dir.Right];

    // The level's floor as numbered squares, with what the search needs precomputed.
    private sealed class Map {
        public readonly Pos[] Tiles;
        public readonly int[,] Next;        // neighbour square by direction, -1 for a wall
        public readonly bool[] Dead;        // no goal can be reached by pushing a box from here
        public readonly bool[] Goal;
        private readonly int[][] _distance; // pushes from each square to each goal
        private readonly Dictionary<Pos, int> _index = [];

        public int Count => Tiles.Length;

        public Map(Level level) {
            Tiles = level.Floor.OrderBy(p => p.R).ThenBy(p => p.C).ToArray();
            for (int i = 0; i < Tiles.Length; i++) {
                _index[Tiles[i]] = i;
            }
            Next = new int[Tiles.Length, 4];
            Goal = new bool[Tiles.Length];
            for (int i = 0; i < Tiles.Length; i++) {
                for (int d = 0; d < 4; d++) {
                    Next[i, d] = _index.TryGetValue(Tiles[i].Step(Dirs[d]), out int n) ? n : -1;
                }
                Goal[i] = level.IsGoal(Tiles[i]);
            }

            // Pull boxes back from each goal: a square is live when some goal can be reached from it. Reverse mode: push
            // boxes back from each target (a square is live when some target can be reached from it by pulls).
            bool reverse = level.IsReverse;
            var goals = Enumerable.Range(0, Tiles.Length).Where(i => Goal[i]).ToArray();
            _distance = new int[goals.Length][];
            Dead = Enumerable.Repeat(true, Tiles.Length).ToArray();
            for (int g = 0; g < goals.Length; g++) {
                var dist = Enumerable.Repeat(int.MaxValue, Tiles.Length).ToArray();
                var queue = new Queue<int>();
                dist[goals[g]] = 0;
                queue.Enqueue(goals[g]);
                while (queue.Count > 0) {
                    int b = queue.Dequeue();
                    Dead[b] = false;
                    for (int d = 0; d < 4; d++) {
                        // Pull the box from b one square toward d: the player stands at b+d and steps to b+2d.
                        // Reverse mode: the box came to b by a pull toward the opposite of d, from b+d, the player
                        // stepping from b to the square past it (b-d).
                        int to = Next[b, d];
                        if (to < 0 || dist[to] != int.MaxValue) {
                            continue;
                        }
                        if (reverse ? Next[b, Opposite(d)] < 0 : Next[to, d] < 0) {
                            continue;
                        }
                        dist[to] = dist[b] + 1;
                        queue.Enqueue(to);
                    }
                }
                _distance[g] = dist;
            }
        }

        public int Index(Pos p) => _index[p];

        public bool AllOnGoals(int[] boxes) => boxes.All(b => Goal[b]);

        // A lower bound on the pushes left: each box to its nearest goal.
        public int Estimate(int[] boxes) {
            int sum = 0;
            foreach (int b in boxes) {
                int best = int.MaxValue;
                foreach (var dist in _distance) {
                    best = Math.Min(best, dist[b]);
                }
                sum += best;
            }
            return sum;
        }

        // The squares the player can walk to from start, boxes in the way.
        public bool[] Reach(int start, bool[] occupied) {
            var reach = new bool[Tiles.Length];
            var stack = new Stack<int>();
            reach[start] = true;
            stack.Push(start);
            while (stack.Count > 0) {
                int p = stack.Pop();
                for (int d = 0; d < 4; d++) {
                    int n = Next[p, d];
                    if (n >= 0 && !reach[n] && !occupied[n]) {
                        reach[n] = true;
                        stack.Push(n);
                    }
                }
            }
            return reach;
        }

        // A box just pushed to b is in a 2 × 2 block of boxes and walls, with some box of the block off its goal:
        // no box of such a block can ever move again.
        public bool Freezes(int b, bool[] occupied) {
            foreach (var v in new[] { Dir.Up, Dir.Down }) {
                foreach (var h in new[] { Dir.Left, Dir.Right }) {
                    int side = IndexOf(Tiles[b].Step(v));
                    int across = IndexOf(Tiles[b].Step(h));
                    int corner = IndexOf(Tiles[b].Step(v).Step(h));
                    if (!Solid(side, occupied) || !Solid(across, occupied) || !Solid(corner, occupied)) {
                        continue;
                    }
                    bool offGoal = !Goal[b]
                        || (side >= 0 && !Goal[side])
                        || (across >= 0 && !Goal[across])
                        || (corner >= 0 && !Goal[corner]);
                    if (offGoal) {
                        return true;
                    }
                }
            }
            return false;
        }

        private int IndexOf(Pos p) => _index.TryGetValue(p, out int i) ? i : -1;

        private static bool Solid(int square, bool[] occupied) => square < 0 || occupied[square];
    }
}

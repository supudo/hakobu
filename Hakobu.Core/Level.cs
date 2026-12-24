namespace Hakobu.Core;

// An immutable Sokoban level, built from standard notation:
// # wall, @ player, + player on goal, $ box, * box on goal, . goal,
// space (or - / _) floor. p P b B are accepted as aliases of @ + $ *.
public sealed class Level {
    // Number of rows of the map (the bounding box).
    public int Rows { get; }
    // Number of columns of the map (the longest row).
    public int Cols { get; }
    // Tiles written as #. Only these are drawn as walls.
    public IReadOnlySet<Pos> Walls { get; }
    public IReadOnlySet<Pos> Goals { get; }
    // Floor tiles the player can ever stand on: the area reachable from the start, ignoring boxes.
    public IReadOnlySet<Pos> Floor { get; }
    public Pos Start { get; }
    public IReadOnlyList<Pos> StartBoxes { get; }

    // The map as written (normalised notation, no trailing blanks).
    public IReadOnlyList<string> Map { get; }

    // Level number within its pack (1-based), or 0 when unknown.
    public int Number { get; init; }
    public string Title { get; init; } = "";
    // Stored solution in LURD notation, or null.
    public string? Solution { get; init; }

    // Reverse mode (ReverseMode.Reversed): the normal level this one plays backwards, or null for a normal level. In a
    // reversed level the goals are the targets (the normal level's start box squares), the boxes start on the normal
    // goals, and the game is won once every box is on a target and the player can walk to ReturnSquare.
    public Level? Original { get; init; }
    public bool IsReverse => Original != null;
    // Where the player starts in the normal level: a reverse game ends with this square reachable.
    public Pos ReturnSquare => Original?.Start ?? Start;

    // A level may have no boxes (tutorial steps); it then counts as solved from the start.
    public Level(IReadOnlyList<string> rows) {
        var map = rows.Select(Normalize).ToList();
        while (map.Count > 0 && map[^1].Trim().Length == 0) {
            map.RemoveAt(map.Count - 1);
        }

        while (map.Count > 0 && map[0].Trim().Length == 0) {
            map.RemoveAt(0);
        }

        if (map.Count == 0) {
            throw new FormatException("Level has no map.");
        }

        Map = map;
        Rows = map.Count;
        Cols = map.Max(r => r.Length);

        var walls = new HashSet<Pos>();
        var goals = new HashSet<Pos>();
        var boxes = new List<Pos>();
        Pos? start = null;
        for (int r = 0; r < map.Count; r++) {
            for (int c = 0; c < map[r].Length; c++) {
                var p = new Pos(r, c);
                switch (map[r][c]) {
                    case '#': walls.Add(p); break;
                    case '.': goals.Add(p); break;
                    case '$': boxes.Add(p); break;
                    case '*': boxes.Add(p); goals.Add(p); break;
                    case '@':
                    case '+':
                        if (start != null) {
                            throw new FormatException($"Level has more than one player (row {r + 1}).");
                        }

                        start = p;
                        if (map[r][c] == '+') {
                            goals.Add(p);
                        }

                        break;
                    case ' ': break;
                    default: throw new FormatException($"Unknown map character '{map[r][c]}' at row {r + 1}, column {c + 1}.");
                }
            }
        }

        Start = start ?? throw new FormatException("Level has no player (@ or +).");
        if (boxes.Count != goals.Count) {
            throw new FormatException($"Level has {boxes.Count} boxes but {goals.Count} goals.");
        }

        // Flood fill from the player, through anything that is not a wall, inside the bounding box.
        var floor = new HashSet<Pos>();
        var stack = new Stack<Pos>();
        stack.Push(Start);
        while (stack.Count > 0) {
            var p = stack.Pop();
            if (p.R < 0 || p.C < 0 || p.R >= Rows || p.C >= Cols || walls.Contains(p) || !floor.Add(p)) {
                continue;
            }

            foreach (var d in DirExtensions.All) {
                stack.Push(p.Step(d));
            }
        }
        // The map is open if the fill reached the bounding box edge without a wall: the level is not enclosed.
        if (floor.Any(p => p.R == 0 || p.C == 0 || p.R == Rows - 1 || p.C == Cols - 1)) {
            throw new FormatException("Level is not enclosed by walls.");
        }

        foreach (var b in boxes) {
            if (!floor.Contains(b)) {
                throw new FormatException($"Box at row {b.R + 1}, column {b.C + 1} is outside the playable area.");
            }
        }

        Walls = walls;
        Goals = goals;
        Floor = floor;
        StartBoxes = boxes;
    }

    private static string Normalize(string row) {
        var chars = row.TrimEnd().ToCharArray();
        for (int i = 0; i < chars.Length; i++) {
            chars[i] = chars[i] switch {
                '-' or '_' or '\t' => ' ',
                'p' => '@',
                'P' => '+',
                'b' => '$',
                'B' => '*',
                var ch => ch,
            };
        }

        return new string(chars);
    }

    // True when the player or a box can never occupy this tile (walls and outside space).
    public bool IsWall(Pos p) => !Floor.Contains(p);
    public bool IsGoal(Pos p) => Goals.Contains(p);
    public bool IsFloor(Pos p) => Floor.Contains(p);
    public int BoxCount => StartBoxes.Count;

    // Parses a single level in standard notation. Lines starting with ; are ignored.
    public static Level Parse(string xsb) => LevelParser.ParseXsb(xsb).Single();

    public override string ToString() => Title.Length > 0 ? Title : $"Level {Number}";
}

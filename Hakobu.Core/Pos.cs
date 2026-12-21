namespace Hakobu.Core;

// A board cell. R = row (0 at the top), C = column (0 at the left).
public readonly record struct Pos(int R, int C) {
    public Pos Step(Dir d) => d switch {
        Dir.Up => new(R - 1, C),
        Dir.Down => new(R + 1, C),
        Dir.Left => new(R, C - 1),
        _ => new(R, C + 1),
    };

    public override string ToString() => $"({R},{C})";
}

public enum Dir { Up, Down, Left, Right }

public static class DirExtensions {
    public static readonly IReadOnlyList<Dir> All = [Dir.Up, Dir.Down, Dir.Left, Dir.Right];

    public static Dir Opposite(this Dir d) => d switch {
        Dir.Up => Dir.Down,
        Dir.Down => Dir.Up,
        Dir.Left => Dir.Right,
        _ => Dir.Left,
    };

    public static (int dr, int dc) Delta(this Dir d) => d switch {
        Dir.Up => (-1, 0),
        Dir.Down => (1, 0),
        Dir.Left => (0, -1),
        _ => (0, 1),
    };

    // LURD letter: lower case for a walk, upper case for a push.
    public static char ToLurd(this Dir d, bool push) {
        char c = d switch { Dir.Up => 'u', Dir.Down => 'd', Dir.Left => 'l', _ => 'r' };
        return push ? char.ToUpperInvariant(c) : c;
    }

    // Parses one LURD letter. push is true for upper case.
    public static bool TryParseLurd(char c, out Dir dir, out bool push) {
        push = char.IsUpper(c);
        switch (char.ToLowerInvariant(c)) {
            case 'u': dir = Dir.Up; return true;
            case 'd': dir = Dir.Down; return true;
            case 'l': dir = Dir.Left; return true;
            case 'r': dir = Dir.Right; return true;
            default: dir = default; push = false; return false;
        }
    }
}

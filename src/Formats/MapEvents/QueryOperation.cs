namespace UAlbion.Formats.MapEvents;

public enum QueryOperation : byte
{
    NonZero = 0,        // Always false
    LessThan = 1,           // LT <  (MAIN.EXE 0x3d9e4)
    LessThanOrEqual = 2,    // LE <= (MAIN.EXE 0x3da08)
    Equals = 3,             // EQ ==
    GreaterThanOrEqual = 4, // GE >=
    GreaterThan = 5,        // GT >
    AlwaysFalse2 = 6,
}
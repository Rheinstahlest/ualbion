namespace UAlbion.Base;

public enum Ink : byte
{
    White = 1,
    Yellow = 2,
    YellowOrange = 6
    /* Inks:
    1: Regular white
    2: Yellow
    6: Yellow/orange
    +64: Damaged
    ??: Gray
    */,
    Gray = 7,

    // Only used by the mods, for shining letters:
    Orange = 100,
    Red = 101,
    Violet = 102,
    Blue = 103,
    Green = 104
}
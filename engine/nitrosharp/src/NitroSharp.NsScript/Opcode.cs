namespace NitroSharp.NsScript;

public enum Opcode : byte
{
    Nop = 0x00,

    LoadImm0 = 0x10,        // <>
    LoadImm1 = 0x11,        // <>
    LoadImmTrue = 0x12,     // <>
    LoadImmFalse = 0x13,    // <>
    LoadImmNull = 0x14,     // <>
    LoadImmEmptyStr = 0x15, // <>
    LoadImm = 0x16,         // <byte type> <value>
    LoadVar = 0x17,         // <ushort slot>
    LoadFlag = 0x18,        // <ushort slot>

    StoreVar = 0x19,        // <ushort slot>
    StoreFlag = 0x1A,       // <ushort slot>

    Inc = 0x1B,             // <>
    Dec = 0x1C,             // <>
    Neg = 0x1D,             // <>
    Invert = 0x1E,          // <>
    Delta = 0x1F,           // <>

    Equal = 0x20,           // <>
    NotEqual = 0x21,        // <>
    Binary = 0x22,          // <byte operator>

    Pop = 0x23,             // <>

    Jump = 0x30,            // <short offset>
    JumpIfTrue = 0x31,      // <short offset>
    JumpIfFalse = 0x32,     // <short offset>
    Dispatch = 0x33,        // <byte function> <byte argCount>
    Call = 0x34,            // <ushort subroutine>
    CallFar = 0x35,         // <ushort module> <ushort subroutine>
    CallChapter = 0x36,     // <ushort module>
    CallScene = 0x37,       // <ushort module> <ushort scene>
    Return = 0x38,          // <>
    CallIndirect = 0x39,    // <byte subroutineKind>, target string on the stack

    SelectLoopStart = 0x40, // <>
    IsPressed = 0x41,       // <ushort token>
    SelectLoopEnd = 0x42,   // <>
    SelectEnd = 0x43,       // <>
    BezierStart = 0x44,     // <>
    BezierEndSeg = 0x45,    // <>
    BezierEnd = 0x46,       // <>
    IsPressedIndirect = 0x47, // <>, choice name on the stack

    ActivateBlock = 0x50,   // <>

    MakeArray = 0x60,        // <byte count>
    LoadVarIndexed = 0x61,   // <ushort token> <byte count>
    LoadFlagIndexed = 0x62,  // <ushort token> <byte count>
    StoreVarIndexed = 0x63,  // <ushort token> <byte count>
    StoreFlagIndexed = 0x64, // <ushort token> <byte count>
    AssocVar = 0x65,         // <ushort token> <byte keyCount>
    AssocFlag = 0x66,        // <ushort token> <byte keyCount>
    AssocVarIndexed = 0x67,  // <ushort token> <byte indexCount> <byte keyCount>
    AssocFlagIndexed = 0x68, // <ushort token> <byte indexCount> <byte keyCount>
}

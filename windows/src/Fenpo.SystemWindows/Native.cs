using System.Runtime.InteropServices;

namespace Fenpo.SystemWindows;

#pragma warning disable CS0649 // Windows fills these in.

/// <summary>
/// Windows' functions and structures, named and ordered as in the SDK's headers.
/// </summary>
internal static unsafe partial class Native
{
    [LibraryImport("advapi32.dll", SetLastError = true)]
    public static partial int StartServiceCtrlDispatcherW(ServiceEntry* table);

    [LibraryImport("advapi32.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial nint RegisterServiceCtrlHandlerExW(string name, delegate* unmanaged<uint, uint, void*, void*, uint> handler, nint context);

    [LibraryImport("advapi32.dll")]
    public static partial int SetServiceStatus(nint service, ServiceStatus* status);

    [LibraryImport("advapi32.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial nint OpenSCManagerW(string? machine, string? database, uint access);

    [LibraryImport("advapi32.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial nint OpenServiceW(nint manager, string name, uint access);

    [LibraryImport("advapi32.dll")]
    public static partial int DeleteService(nint service);

    [LibraryImport("advapi32.dll")]
    public static partial int CloseServiceHandle(nint handle);

    [LibraryImport("advapi32.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int ConvertStringSecurityDescriptorToSecurityDescriptorW(string text, uint revision, nint* descriptor, uint* size);

    [LibraryImport("advapi32.dll")]
    public static partial int OpenProcessToken(nint process, uint access, nint* token);

    [LibraryImport("advapi32.dll")]
    public static partial int DuplicateTokenEx(nint token, uint access, nint attributes, int level, int kind, nint* copy);

    [LibraryImport("advapi32.dll")]
    public static partial int SetTokenInformation(nint token, int kind, void* data, int length);

    [LibraryImport("advapi32.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int CreateProcessAsUserW(nint token, string program, char* command, nint processAttributes, nint threadAttributes, int inherit, uint flags, nint environment, nint folder, StartupInfo* startup, ProcessInfo* process);

    [LibraryImport("kernel32.dll")]
    public static partial int GetPackageFamilyName(nint process, uint* length, char* name);

    [LibraryImport("kernel32.dll")]
    public static partial int GetPackageFullName(nint process, uint* length, char* name);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int GetStagedPackagePathByFullName(string fullName, uint* length, char* path);

    [LibraryImport("kernel32.dll")]
    public static partial int QueryFullProcessImageNameW(nint process, uint flags, char* path, uint* length);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int MoveFileExW(string from, string? to, uint flags);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial nint CreateNamedPipeW(string name, uint mode, uint kind, uint most, uint outgoing, uint incoming, uint timeout, SecurityAttributes* attributes);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    public static partial int ConnectNamedPipe(nint pipe, nint overlapped);

    [LibraryImport("kernel32.dll")]
    public static partial int GetNamedPipeClientProcessId(nint pipe, uint* id);

    [LibraryImport("kernel32.dll")]
    public static partial int ProcessIdToSessionId(uint id, uint* session);

    [LibraryImport("kernel32.dll")]
    public static partial nint OpenProcess(uint access, int inherit, uint id);

    [LibraryImport("kernel32.dll")]
    public static partial nint GetCurrentProcess();

    [LibraryImport("kernel32.dll")]
    public static partial int SetHandleInformation(nint handle, uint mask, uint flags);

    [LibraryImport("kernel32.dll")]
    public static partial nint CreateJobObjectW(nint attributes, nint name);

    [LibraryImport("kernel32.dll")]
    public static partial int SetInformationJobObject(nint job, int kind, void* data, uint length);

    [LibraryImport("kernel32.dll")]
    public static partial int AssignProcessToJobObject(nint job, nint process);

    [LibraryImport("kernel32.dll")]
    public static partial uint ResumeThread(nint thread);

    [LibraryImport("kernel32.dll")]
    public static partial int TerminateProcess(nint process, uint code);

    [LibraryImport("kernel32.dll")]
    public static partial int CloseHandle(nint handle);

    [LibraryImport("kernel32.dll")]
    public static partial int ReadFile(nint file, byte* to, uint length, uint* read, nint overlapped);

    [LibraryImport("kernel32.dll")]
    public static partial int WriteFile(nint file, byte* from, uint length, uint* written, nint overlapped);

    [LibraryImport("kernel32.dll")]
    public static partial nint CreateFileMappingW(nint file, nint attributes, uint protection, uint high, uint low, nint name);

    [LibraryImport("kernel32.dll")]
    public static partial nint MapViewOfFile(nint mapping, uint access, uint high, uint low, nuint length);

    [LibraryImport("kernel32.dll")]
    public static partial int UnmapViewOfFile(nint view);

    [LibraryImport("kernel32.dll")]
    public static partial int DuplicateHandle(nint process, nint handle, nint target, nint* copy, uint access, int inherit, uint options);

    [LibraryImport("kernel32.dll")]
    public static partial uint SetThreadExecutionState(uint flags);

    [LibraryImport("user32.dll")]
    public static partial int SetProcessDpiAwarenessContext(nint context);

    [LibraryImport("user32.dll")]
    public static partial nint OpenInputDesktop(uint flags, int inherit, uint access);

    [LibraryImport("user32.dll")]
    public static partial int SetThreadDesktop(nint desktop);

    [LibraryImport("user32.dll")]
    public static partial int CloseDesktop(nint desktop);

    [LibraryImport("user32.dll")]
    public static partial int GetUserObjectInformationW(nint handle, int index, void* data, uint length, uint* needed);

    [LibraryImport("user32.dll")]
    public static partial uint SendInput(uint count, Input* inputs, int size);

    [LibraryImport("user32.dll")]
    public static partial int SetCursorPos(int x, int y);

    [LibraryImport("user32.dll")]
    public static partial int GetCursorInfo(CursorInfo* info);

    [LibraryImport("user32.dll")]
    public static partial int GetIconInfo(nint icon, IconInfo* info);

    [LibraryImport("user32.dll")]
    public static partial int DrawIconEx(nint context, int x, int y, nint icon, int width, int height, uint step, nint brush, uint flags);

    [LibraryImport("user32.dll")]
    public static partial nint GetDC(nint window);

    [LibraryImport("user32.dll")]
    public static partial int ReleaseDC(nint window, nint context);

    [LibraryImport("gdi32.dll")]
    public static partial nint CreateCompatibleDC(nint context);

    [LibraryImport("gdi32.dll")]
    public static partial nint CreateDIBSection(nint context, BitmapHeader* header, uint usage, void** pixels, nint section, uint offset);

    [LibraryImport("gdi32.dll")]
    public static partial nint SelectObject(nint context, nint item);

    [LibraryImport("gdi32.dll")]
    public static partial int DeleteObject(nint item);

    [LibraryImport("gdi32.dll")]
    public static partial int DeleteDC(nint context);

    [LibraryImport("gdi32.dll")]
    public static partial int BitBlt(nint to, int x, int y, int width, int height, nint from, int fromX, int fromY, uint how);

    [LibraryImport("gdi32.dll")]
    public static partial int GdiFlush();

    [StructLayout(LayoutKind.Sequential)]
    public struct ServiceEntry
    {
        public char* Name;
        public delegate* unmanaged<uint, char**, void> Main;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct ServiceStatus
    {
        public uint Kind;
        public uint State;
        public uint Accepts;
        public uint ExitCode;
        public uint OwnExitCode;
        public uint Step;
        public uint Wait;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SecurityAttributes
    {
        public int Length;
        public nint Descriptor;
        public int Inherit;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct JobLimits
    {
        public long ProcessTime;
        public long JobTime;
        public uint Flags;
        public nuint LeastMemory;
        public nuint MostMemory;
        public uint MostProcesses;
        public nuint Affinity;
        public uint Priority;
        public uint Scheduling;
        public ulong Reads;
        public ulong Writes;
        public ulong Others;
        public ulong ReadBytes;
        public ulong WrittenBytes;
        public ulong OtherBytes;
        public nuint ProcessMemory;
        public nuint JobMemory;
        public nuint PeakProcess;
        public nuint PeakJob;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct StartupInfo
    {
        public int Size;
        public char* Reserved;
        public char* Desktop;
        public char* Title;
        public int X;
        public int Y;
        public int Width;
        public int Height;
        public int Columns;
        public int Rows;
        public int Fill;
        public uint Flags;
        public ushort Show;
        public ushort MoreSize;
        public byte* More;
        public nint In;
        public nint Out;
        public nint Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct ProcessInfo
    {
        public nint Process;
        public nint Thread;
        public uint ProcessId;
        public uint ThreadId;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MouseInput
    {
        public int Dx;
        public int Dy;
        public uint Data;
        public uint Flags;
        public uint Time;
        public nint Extra;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct KeyboardInput
    {
        public ushort VirtualKey;
        public ushort Scan;
        public uint Flags;
        public uint Time;
        public nint Extra;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct CursorInfo
    {
        public int Size;
        public uint Flags;
        public nint Cursor;
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct IconInfo
    {
        public int Icon;
        public uint HotspotX;
        public uint HotspotY;
        public nint Mask;
        public nint Color;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct BitmapHeader
    {
        public int Size;
        public int Width;
        public int Height;
        public ushort Planes;
        public ushort Bits;
        public uint Compression;
        public uint ImageSize;
        public int XPerMeter;
        public int YPerMeter;
        public uint Used;
        public uint Important;
    }

    [StructLayout(LayoutKind.Explicit, Size = 40)]
    public struct Input
    {
        [FieldOffset(0)]
        public uint Type;

        [FieldOffset(8)]
        public MouseInput Mouse;

        [FieldOffset(8)]
        public KeyboardInput Keyboard;
    }
}

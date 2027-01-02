using System.Runtime.InteropServices;
using Fenpo.Core.SystemWindows;

namespace Fenpo.SystemWindows;

/// <summary>
/// Lets Fenpo in, and nobody else. Every connection gets an agent of its own in the session of the user, which ends with it.
/// </summary>
internal static unsafe class Door
{
    // One for input and one for the picture; a few more while a connection changes hands.
    private const int _mostAgents = 6;

    /// <summary>
    /// Waits for connections until the process ends.
    /// </summary>
    /// <param name="family">Package family that may come in.</param>
    public static void Serve(string family)
    {
        // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE | JOB_OBJECT_LIMIT_ACTIVE_PROCESS
        var limits = new Native.JobLimits { Flags = 0x2000 | 0x8, MostProcesses = _mostAgents };
        var job = Native.CreateJobObjectW(0, 0);

        if (job == 0 || Native.SetInformationJobObject(job, 9, &limits, (uint)sizeof(Native.JobLimits)) == 0)
        {
            return;
        }

        // SYSTEM everything; whoever is signed in here may read and write, but not make another pipe of this name.
        nint security;

        if (Native.ConvertStringSecurityDescriptorToSecurityDescriptorW("D:P(A;;GA;;;SY)(A;;0x12019b;;;IU)", 1, &security, null) == 0)
        {
            return;
        }

        var attributes = new Native.SecurityAttributes { Length = sizeof(Native.SecurityAttributes), Descriptor = security };

        // FILE_FLAG_FIRST_PIPE_INSTANCE: whoever took the name before is not Fenpo's helper.
        var first = 0x80000u;

        while (true)
        {
            // PIPE_ACCESS_DUPLEX; PIPE_TYPE_BYTE | PIPE_REJECT_REMOTE_CLIENTS
            var pipe = Native.CreateNamedPipeW($@"\\.\pipe\{SystemWire.PipeName}", 3 | first, 8, 255, 65536, 65536, 0, &attributes);

            if (pipe == -1)
            {
                if (first != 0)
                {
                    return;
                }

                Thread.Sleep(1000);
                continue;
            }

            first = 0;

            // ERROR_PIPE_CONNECTED: it was there before the wait began.
            if (Native.ConnectNamedPipe(pipe, 0) != 0 || Marshal.GetLastPInvokeError() == 535)
            {
                LetIn(pipe, family, job);
            }

            _ = Native.CloseHandle(pipe);
        }
    }

    private static void LetIn(nint pipe, string family, nint job)
    {
        uint id, session;

        if (Native.GetNamedPipeClientProcessId(pipe, &id) == 0)
        {
            return;
        }

        // PROCESS_QUERY_LIMITED_INFORMATION | PROCESS_DUP_HANDLE
        var client = Native.OpenProcess(0x1000 | 0x40, 0, id);

        if (client == 0)
        {
            return;
        }

        if (Packages.IsFenpo(client, family) && Native.ProcessIdToSessionId(id, &session) != 0 && session != 0)
        {
            Start(pipe, client, session, job);
        }

        _ = Native.CloseHandle(client);
    }

    private static void Start(nint pipe, nint client, uint session, nint job)
    {
        nint own, token;

        // TOKEN_DUPLICATE; MAXIMUM_ALLOWED, SecurityIdentification, TokenPrimary
        if (Native.OpenProcessToken(Native.GetCurrentProcess(), 2, &own) == 0)
        {
            return;
        }

        var copied = Native.DuplicateTokenEx(own, 0x2000000, 0, 1, 1, &token);
        _ = Native.CloseHandle(own);

        if (copied == 0)
        {
            return;
        }

        // TokenSessionId. HANDLE_FLAG_INHERIT only for these two; the service does one thing at a time.
        if (Native.SetTokenInformation(token, 12, &session, sizeof(uint)) != 0
            && Native.SetHandleInformation(pipe, 1, 1) != 0
            && Native.SetHandleInformation(client, 1, 1) != 0)
        {
            var path = Environment.ProcessPath!;
            var line = $"\"{path}\" agent {pipe} {client}\0".ToCharArray();

            fixed (char* command = line)
            fixed (char* desktop = @"winsta0\default")
            {
                var startup = new Native.StartupInfo { Size = sizeof(Native.StartupInfo), Desktop = desktop };
                Native.ProcessInfo process;

                // CREATE_SUSPENDED | CREATE_NO_WINDOW: it is in the job before it does anything.
                if (Native.CreateProcessAsUserW(token, path, command, 0, 0, 1, 0x4 | 0x08000000, 0, 0, &startup, &process) != 0)
                {
                    if (Native.AssignProcessToJobObject(job, process.Process) != 0)
                    {
                        _ = Native.ResumeThread(process.Thread);
                    }
                    else
                    {
                        _ = Native.TerminateProcess(process.Process, 1);
                    }

                    _ = Native.CloseHandle(process.Thread);
                    _ = Native.CloseHandle(process.Process);
                }
            }
        }

        _ = Native.CloseHandle(token);
    }
}

using System.Globalization;
using Fenpo.SystemWindows;

// Windows starts "service <package family>"; the service starts "agent <pipe> <process>" for each connection, with handles
// that only it can hand down.
switch (args)
{
    case ["service", var family]:
        return ServiceHost.Run(family);
    case ["agent", var pipe, var client]:
        return Agent.Run(nint.Parse(pipe, CultureInfo.InvariantCulture), nint.Parse(client, CultureInfo.InvariantCulture));
    default:
        return 1;
}

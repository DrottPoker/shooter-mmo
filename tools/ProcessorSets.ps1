# Splits the logical processors into the fast ones, for the services that a run measures, and the
# others, for what makes the load. Dot-source it. docs/CAPACITY.md says why.

# The two affinity masks. A computer with one kind of processor gives its first half to the services.
function Get-ProcessorSets {
    if (-not ("ProcessorTopology" -as [type])) {
        Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;

public static class ProcessorTopology
{
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemCpuSetInformation(IntPtr information, uint length, out uint needed, IntPtr process, uint flags);

    // The efficiency class of every logical processor; the highest is the fastest.
    public static int[] Classes()
    {
        uint length;
        GetSystemCpuSetInformation(IntPtr.Zero, 0, out length, IntPtr.Zero, 0);
        IntPtr buffer = Marshal.AllocHGlobal((int)length);
        try
        {
            if (!GetSystemCpuSetInformation(buffer, length, out length, IntPtr.Zero, 0))
            {
                throw new System.ComponentModel.Win32Exception();
            }

            int[] classes = new int[Environment.ProcessorCount];
            for (int offset = 0; offset < length; offset += Marshal.ReadInt32(buffer, offset))
            {
                int processor = Marshal.ReadByte(buffer, offset + 14);
                if (processor < classes.Length)
                {
                    classes[processor] = Marshal.ReadByte(buffer, offset + 18);
                }
            }

            return classes;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }
}
'@
    }

    $classes = [ProcessorTopology]::Classes()
    $all = 0..($classes.Count - 1)
    $fastest = ($classes | Measure-Object -Maximum).Maximum
    $services = @($all | Where-Object { $classes[$_] -eq $fastest })
    if ($services.Count -eq $classes.Count) {
        $services = @($all | Select-Object -First ([Math]::Max(1, [int][Math]::Floor($classes.Count / 2))))
    }

    $load = @($all | Where-Object { $services -notcontains $_ })
    if ($load.Count -eq 0) { $load = $services }
    [pscustomobject]@{ services = $services; load = $load }
}

# A program inherits the processors of the one that starts it, and .NET counts them when it starts.
# Without processors it gets all of them.
function Set-OwnProcessors([int[]]$Processors) {
    if (-not $Processors) { $Processors = 0..([Environment]::ProcessorCount - 1) }
    [long]$mask = 0
    foreach ($processor in $Processors) { $mask = $mask -bor ([long]1 -shl $processor) }
    [Diagnostics.Process]::GetCurrentProcess().ProcessorAffinity = [IntPtr]$mask
}

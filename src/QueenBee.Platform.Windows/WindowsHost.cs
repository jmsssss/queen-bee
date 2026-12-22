namespace QueenBee.Drivers;

public sealed class WindowsHost : IHostPlatform
{
    public bool Windows => true;
    public async Task<Dictionary<string, string>> Inspect(CancellationToken ct) => new()
    {
        ["appleMobileDeviceService"] = await Child.Check("powershell.exe", ct, "-NoProfile", "-NonInteractive", "-Command", "(Get-Service -DisplayName 'Apple Mobile Device Service' -ErrorAction Stop).Status.ToString()"),
        ["usbDriver"] = await Child.Check("powershell.exe", ct, "-NoProfile", "-NonInteractive", "-Command", "Get-CimInstance Win32_PnPSignedDriver | Where-Object { $_.DeviceName -like '*Apple Mobile Device*' } | Select-Object -ExpandProperty DriverVersion -Unique"),
        ["wdaSigning"] = "PREINSTALLED_REQUIRED"
    };
}

using GHelper.Linux.Helpers;
using GHelper.Linux.Platform.Linux;

namespace GHelper.Linux.Gpu;

/// <summary>Use the native NVIDIA backlight only when the MUX routes the panel to NVIDIA.</summary>
internal static class Fx608jmrBacklight
{
    private const string ConfigPath = "/etc/default/limine";
    private const string UpdatePath = "/usr/bin/limine-mkinitcpio";

    internal sealed class UpdateFailed(string message) : IOException(message);

    public static bool IsApplicable =>
        !SysfsHelper.IsTestMode &&
        AppConfig.ContainsModel("FX608JMR") &&
        File.Exists(ConfigPath) &&
        File.Exists(UpdatePath);

    // The standalone config line belongs to this workaround. Refuse to overwrite
    // an unrelated backlight override. Return "changed" so a rejected MUX write
    // can restore the previous boot configuration.
    private const string UpdateScript = """
        set -euo pipefail
        config=/etc/default/limine
        setting='KERNEL_CMDLINE[default]+="acpi_backlight=native"'
        exec 9>/run/lock/gpu-backlight-mode.lock
        flock 9

        if grep -Fxv -- "$setting" "$config" |
            grep -E '^[[:blank:]]*KERNEL_CMDLINE.*acpi_backlight=' >/dev/null; then
            echo "Another acpi_backlight setting exists in $config" >&2
            exit 1
        fi

        if grep -Fxq -- "$setting" "$config"; then
            current=native
        else
            current=default
        fi
        if [[ $current == "$1" ]]; then
            exit 0
        fi

        backup=$(mktemp)
        trap 'rm -f -- "$backup"' EXIT
        cp -- "$config" "$backup"
        if [[ $1 == native ]]; then
            awk -v setting="$setting" '1; END { print setting }' "$backup" > "$config"
        else
            awk -v setting="$setting" '$0 != setting' "$backup" > "$config"
        fi
        if ! /usr/bin/limine-mkinitcpio >&2; then
            cat "$backup" > "$config"
            /usr/bin/limine-mkinitcpio >&2 || echo "Could not restore the original Limine entries" >&2
            exit 1
        fi
        echo changed
        """;

    public static bool SetNative(bool native)
    {
        var (stdout, stderr, exitCode) = SysfsHelper.RunSudoOrPkexecEx(
            "/usr/bin/bash", ["-c", UpdateScript, "ghelper-backlight", native ? "native" : "default"],
            sudoTimeoutMs: 180000, pkexecTimeoutMs: 180000);
        if (exitCode != 0)
            throw new UpdateFailed($"Could not update the Limine backlight setting (exit {exitCode}): {stderr.Trim()}");

        return stdout?.Trim() == "changed";
    }
}

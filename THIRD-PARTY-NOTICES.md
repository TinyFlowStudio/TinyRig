# Third-Party Notices

TinyRig's own source code and assets are released under the **MIT License**
(see `LICENSE`). The following third-party components are included or used.

## 1. LibreHardwareMonitorLib (NuGet package, `0.9.6`)

- Project: <https://github.com/LibreHardwareMonitor/LibreHardwareMonitor>
- License: **Mozilla Public License 2.0 (`MPL-2.0`)**
- Usage: Unmodified NuGet package used for real-time hardware sensor monitoring
  (CPU, GPU, Memory, Motherboard, Storage, Fans, Battery).

## 2. System.Management (NuGet package, `10.0.2`)

- Project: <https://github.com/dotnet/runtime>
- License: **MIT License**
- Usage: WMI queries for hardware specs, BIOS/motherboard metadata, and display
  EDID parameters.

## 3. PawnIO Modules (bundled, unmodified)

Byte-for-byte copies from official PawnIO.Modules release `0.2.12`:

| File | SHA-256 | Size |
| --- | --- | --- |
| `modules/LpcThinkpadEC.bin` | `54BBF7F10D3511ABFFF167597485926DDF1587045F6AE849671CFAA85F97A1DB` | 26,388 bytes |
| `modules/LpcACPIEC.bin` | `C38FD116E7AFF4D1FDB0A494E296BE0A6708E5A22FC72F14587442FB7F8F7906` | 2,612 bytes |

- Project: <https://github.com/namazso/PawnIO.Modules>
- License: **GNU Lesser General Public License, version 2.1 or later (`LGPL-2.1-or-later`)**
- Full license text: `modules/COPYING`
- Usage: Loaded unmodified inside the user-installed signed PawnIO driver
  (<https://pawnio.eu/>) via `DeviceIoControl`. TinyRig verifies SHA-256 hashes
  before loading. The PawnIO driver itself is **not** bundled.

## 4. Optional External Tools (not bundled)

- **RyzenAdj** (<https://github.com/FlyGoat/RyzenAdj>, `LGPL-3.0`): Not bundled.
  If a user places `ryzenadj.exe` in the TinyRig directory or `PATH`, TinyRig
  can invoke it to apply AMD Ryzen SMU power/thermal limits.

## 5. Protocol & Register References

- [TPFanCtrl2](https://github.com/mackid1993/TPFanCtrl2)
- [Linux kernel `thinkpad_acpi.c`](https://git.kernel.org/pub/scm/linux/kernel/git/torvalds/linux.git/tree/drivers/platform/x86/thinkpad_acpi.c)

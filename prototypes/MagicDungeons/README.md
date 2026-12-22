# Magic dungeons: prototype

Locks programs behind a password or Windows Hello by encrypting them, for a future HDE module. Not
part of HDE's solution, build or installer. **Only for throwaway copies of programs.**

## How it works
- `app.exe` is encrypted to `app.exe.dungeon` and a launcher takes its place, with its icon and name.
- Started from anywhere, the launcher asks. Then the original is put back, runs in a job, and the
  launcher returns when it closes. The encrypted file stays the whole time, so closing encrypts nothing.
- Each file has its own AES-256-GCM key, encrypted with the vault's RSA-3072 public key. So locking an
  update needs no password; opening always does.
- The vault's private key is encrypted once for each thing that opens it: the password, the master
  password, the recovery code (PBKDF2-SHA512, 600,000 rounds) and each Windows Hello (a signature of
  its key). No password is kept.
- While a program is open, a new start of it from outside is stopped until it's allowed. What it starts
  itself isn't.

## Trying it
```
sh build.sh <folder>
<folder>/tool/dungeon.exe test <folder>/work [a copy of msedge.exe, with its folder]
<folder>/tool/dungeon.exe hello      (Windows asks up to three times)
```
`dungeon.exe` alone lists the rest. `DUNGEON_HOME` says where the vault is.

In Windows Sandbox: `sh Sandbox/sandbox.sh <folder>` builds a kit, starts the Sandbox and runs
[Sandbox/inside.ps1](Sandbox/inside.ps1) there; the results come back in `<folder>/results`.

## Results (2026-12-20, Windows 11 build 29728, 8 GB)
| Question | Answer |
|---|---|
| Does it run without the password? | No: neither started directly, copied, renamed nor with the launcher deleted |
| Arguments, input, output, exit code, folder | Arrive as given |
| A crash at any of 15 steps, or while open | Nothing lost; locked again without a password. Simulated by ending the process, not by cutting the power |
| An update, while locked or open | Noticed, and the new version locked |
| Started again while open | Stopped in 8 to 30 ms, before the test program did anything |
| Edge (a dozen processes, its sandbox) | Works, asked for once |
| Microsoft Defender | Nothing found, live or by scanning |
| Windows Hello as a key | Works: kept in the TPM, always the same signature |
| Time it adds | Some 1.5 s for a small program, half of it the password's. Watching: 3 to 10 % of one core while open |

## In Windows Sandbox (2026-12-22, build 29716, UAC off as the Sandbox has it)
One vault for the PC in ProgramData, programs locked by the Sandbox's administrator, then used by a
standard user (ana), a second administrator (bea) and the administrator itself.
| Question | Answer |
|---|---|
| The prototype's own tests, Edge included, on a clean Windows | All 68 pass |
| Other accounts and administrators, without the password or with a wrong one | Not run, for every one |
| The same, with the password | Runs for every one, and is locked again after |
| A program in Program Files, a standard user with the password | **Fails**: they can't write the decrypted program there. Left locked and whole |
| The same, an administrator | Runs |
| A standard user replacing or deleting a locked program in Program Files | Refused by Windows |
| A standard user deleting the encrypted file where users can write (C:\Apps) | **Deleted**: the program is lost for everyone, though nobody could open it |
| While ana has it open, ana starts it again | Stopped in 2 ms, asked for |
| While ana has it open, bea or an administrator starts it | **Runs without being asked**: ana's guard can't touch other accounts' processes |
| The same with a guard as SYSTEM (the `guard` command, from a scheduled task) | Stopped in 4 to 10 ms, elevated administrators included |
| An administrator copies the open program away | The copy runs without being asked (expected: it's decrypted while open) |

So the guard has to be a service: as the user it can neither open programs in Program Files for
standard users nor stop other accounts. And anyone who can read the vault can try passwords against it
offline (here every user can: ProgramData's default), so the service should be the only one to read it.

## Found on the way, for the module
- A running launcher can be moved away but not put back: a copy goes in its place.
- What's decrypted can stay in use after closing: it's deleted as soon as it can be, so the guard must try again.
- Asking Windows for all its processes' details costs half a core; asking only for their numbers is cheap.
  As a service, the guard can be told by Windows instead.

## Not tried yet
- With UAC on: an administrator account not elevated should behave like ana (the Sandbox has UAC off).
- A real Windows service, told about new processes by Windows rather than looking ten times a second;
  and accounts signed in at the same time on different sessions (fast user switching).
- Store apps, and a fresh copy of the same program installed elsewhere.
- Hiding windows when Windows locks, and encrypting a program's data folder.
- Programs that ask for administrator rights, check their own signature, or have anti-cheat protection.
- A real power cut. On an SSD, deleted decrypted copies might also be recovered with special tools.

## Decided for the module (to be built later)
- Named Magic dungeons (Mazmorras mágicas). Off by default until it's tested in Windows Sandbox
  (done for the prototype; the module's own service to be tested there too).
- Locks and passwords belong to the PC, not to a Windows account: they hold for every account, administrators too.
- It asks every time a program is opened, with no grace period.
- The everyday password is reset from HDE with the master password, or with Hello from an administrator
  account approved with the master password. Hello only works in approved accounts, and can be turned off.
- When Windows locks, locked programs are hidden, and shown again only after their prompt.
- Order: the guard service and the vault; the prompt and Hello; hiding; the settings and the welcome.
  The first is done (2026-12-22): see ROADMAP.md, *Magic dungeons*.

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

## Found on the way, for the module
- A running launcher can be moved away but not put back: a copy goes in its place.
- What's decrypted can stay in use after closing: it's deleted as soon as it can be, so the guard must try again.
- Asking Windows for all its processes' details costs half a core; asking only for their numbers is cheap.
  As a service, the guard can be told by Windows instead.

## Not tried yet
- Windows Sandbox: other accounts, administrators, programs in Program Files, the guard as a service.
- Store apps, and a fresh copy of the same program installed elsewhere.
- Hiding windows when Windows locks, and encrypting a program's data folder.
- Programs that ask for administrator rights, check their own signature, or have anti-cheat protection.
- A real power cut. On an SSD, deleted decrypted copies might also be recovered with special tools.

## Decided for the module (to be built later)
- Named Magic dungeons (Mazmorras mágicas). Off by default until it's tested in Windows Sandbox.
- Locks and passwords belong to the PC, not to a Windows account: they hold for every account, administrators too.
- It asks every time a program is opened, with no grace period.
- The everyday password is reset from HDE with the master password, or with Hello from an administrator
  account approved with the master password. Hello only works in approved accounts, and can be turned off.
- When Windows locks, locked programs are hidden, and shown again only after their prompt.
- Order: the guard service and the vault; the prompt and Hello; hiding; the settings and the welcome.

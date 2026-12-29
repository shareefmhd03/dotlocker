# DotLocker

Lock Windows folders with a password from the right-click menu, without administrator rights. The app's window and program file are called **VaultLock**.

> **This is not encryption.** DotLocker hides a folder and blocks access with Windows (NTFS) permissions. It keeps casual users of your account out. Anyone with administrator rights, who knows how to edit folder permissions, or who reads the drive from another system can still get to the files. For sensitive data use BitLocker or VeraCrypt.

## What it does

- Right-click a folder and lock it with its own password
- Double-click the locked item to enter the password and open it in File Explorer; it locks again when you close the window
- A dashboard, behind a master password, to manage folders, passwords and permissions
- Optional read-only viewing and a hidden mode per folder
- No network access and no account

## Build

Needs Windows 10 or 11 and the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) or newer.

```powershell
dotnet publish VaultLock/VaultLock.csproj -c Release -o dist
dist/VaultLock.exe --setup
```

## What it changes on your PC

Everything is for the current user only:

- the program, settings and salted password hashes (PBKDF2-SHA256) in `%LocalAppData%\VaultLock`
- right-click menu entries and the `.vlock` file type under `HKCU\Software\Classes`
- a sign-in entry (`VaultLockGuard`) that stops locked items being moved or renamed

A locked folder is renamed to a hidden `.vlk_…` folder in the same place, and a `.vlock` item takes its place.

**Unlock every folder before you uninstall** (`VaultLock.exe --uninstall`) or delete `%LocalAppData%\VaultLock`. Keep a backup of anything important.

## Test

`VaultLock.exe --self-test report.txt` locks and unlocks temporary folders and writes the result. It also removes the right-click menu when it finishes, so run setup again afterwards if VaultLock is installed on that PC.

## License

MIT, see [LICENSE](LICENSE).

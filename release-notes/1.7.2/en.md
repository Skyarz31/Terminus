### Startup page: everything that starts with Windows
- **Scheduled tasks at sign-in** (NordVPN, OneDrive...) are listed, like in 1.7.1.
- **Microsoft Store apps** that start with Windows (TranslucentTB, EarTrumpet, Teams, Windows Terminal, Phone Link...) now appear, with the same on/off state as the Windows Task Manager.
- **Third-party services that start automatically** (NordVPN, MySQL, LG, SignalRGB...) are listed too. Windows' own services are left out. Switching one off sets it to manual start; it stays in the list so you can switch it back on. Administrator rights are only asked when needed.
- Diagnostic command: `Terminus.exe --list-startup --out list.txt` writes everything Terminus finds, without opening a window.

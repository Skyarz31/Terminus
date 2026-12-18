### Startup page: apps started by scheduled tasks
- **NordVPN, OneDrive and similar apps now appear** in the Startup page. They don't use the usual Run keys: they start through a scheduled task at sign-in, which Terminus did not list before. You can enable or disable them like the others.
- **"Start with Windows" repairs itself.** If Terminus' own startup entry pointed to a file that no longer exists (folder moved or deleted), it silently points to the running copy again at the next start. A valid entry is never touched.

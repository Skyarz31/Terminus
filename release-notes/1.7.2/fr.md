### Page Démarrage : tout ce qui se lance avec Windows
- **Les tâches planifiées à l'ouverture de session** (NordVPN, OneDrive...) sont listées, comme dans la 1.7.1.
- **Les applications du Microsoft Store** qui démarrent avec Windows (TranslucentTB, EarTrumpet, Teams, Windows Terminal, Liaison avec le téléphone...) apparaissent maintenant, avec le même état activé/désactivé que le Gestionnaire des tâches de Windows.
- **Les services tiers en démarrage automatique** (NordVPN, MySQL, LG, SignalRGB...) sont listés aussi. Les services de Windows lui-même sont exclus. Désactiver un service le passe en démarrage manuel ; il reste dans la liste pour pouvoir le réactiver. Les droits administrateur ne sont demandés que si nécessaire.
- Commande de diagnostic : `Terminus.exe --list-startup --out liste.txt` écrit tout ce que Terminus trouve, sans ouvrir de fenêtre.

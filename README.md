# Terminus

## Télécharger

Va dans l'onglet **Releases** du dépôt, télécharge **Terminus.exe** et double-clique dessus : rien à installer (.NET est inclus dans le fichier).
Comme le fichier n'est pas signé numériquement, Windows SmartScreen peut afficher « Windows a protégé votre PC » : clique sur **Informations complémentaires** puis **Exécuter quand même**.


Gestionnaire de processus Windows **gratuit, léger et local**, avec un clic droit global :
**Ctrl + Maj + clic droit** sur n'importe quelle application → menu « Fermer le processus ».

Terminus utilise uniquement des API Windows (`TerminateProcess`, `WM_CLOSE`, Restart Manager, SCM…).
Il n'appelle ni `taskmgr.exe`, ni `taskkill.exe`, ni l'option développeur « Terminer la tâche » de Windows 11.
Aucune télémétrie. Le seul accès réseau est facultatif : la recherche de nouvelles versions (voir « Mises à jour » ci-dessous) ; le bouton « Rechercher en ligne » ouvre simplement votre navigateur, à la demande.

## Prérequis

- Windows 10 22H2 ou Windows 11, x64
- [SDK .NET 8](https://dotnet.microsoft.com/download/dotnet/8.0) pour compiler (le runtime .NET 8 Desktop suffit pour lancer)

## Compiler et lancer

```powershell
dotnet build
dotnet run --project src/Terminus
dotnet test
```

L'exécutable se trouve ensuite dans `src/Terminus/bin/Debug/net8.0-windows10.0.17763.0/Terminus.exe`.

## Raccourcis

| Raccourci | Action |
|---|---|
| Ctrl + Maj + clic droit | Menu de fermeture sur n'importe quelle appli (modifiable dans les réglages) |
| Ctrl + Alt + Échap | Afficher / masquer Terminus (modifiable) |
| Ctrl + F | Rechercher |
| F5 | Actualiser |
| Suppr / Maj + Suppr | Fermer / forcer l'arrêt de la sélection |
| Entrée | Infos du processus |

## Fonctions

- Liste par application, en arborescence ou à plat ; mode Simple et mode Détaillé (colonnes au choix)
- Sections Applications / Processus en arrière-plan / Processus Windows, carte de chaleur
- Détail : éditeur, signature, chemin, ligne de commande, utilisateur, niveau d'intégrité, mini-graphiques
- Badges « Système critique », « Prudence », « Sûr à fermer » avec explication
- Couleur de charge : les cellules CPU / mémoire / disque / réseau passent du jaune à l'orange puis au rouge quand un processus consomme beaucoup (un cœur saturé est déjà orange)
- Processus indispensables à Windows : cadenas, barre et fond bleus (Terminus refuse de les fermer)
- Processus « À vérifier » : bandeau violet et infobulle qui explique pourquoi (faux nom de processus Windows, signature invalide, programme non signé lancé depuis Temp ou Téléchargements, faux document `.pdf.exe`, comportement inhabituel…)
- Qui utilise ce fichier ? (glisser-déposer, Restart Manager)
- Connexions TCP/UDP par processus, recherche par port exact, fermeture d'une connexion
- **Performances** (comme le Gestionnaire des tâches) : processeur, mémoire, chaque disque, chaque carte réseau et chaque GPU, avec graphique des 60 dernières secondes. Mode simple = l'essentiel ; mode expert = threads, cache, mémoire engagée, temps de réponse du disque, IPv6/MAC/passerelle, pilote GPU…
- Historique local (SQLite, **30 jours** par défaut : un point système toutes les 10 s, les 5 processus les plus actifs chaque minute), règles par programme, détection d'anomalies
- **Rapport de diagnostic** : un .zip (résumé, journal, erreurs, réglages, historique en CSV) exporté à la demande (Réglages → À propos), ou créé automatiquement en cas d'erreur / chaque jour. Il reste sur le PC : Terminus ne l'envoie jamais.
- Services et applications au démarrage, zone de notification, alertes CPU

## Mises à jour

- Le numéro de version, en bas à gauche, devient « ↑ x.y.z » quand une version plus récente existe. Un clic ouvre la fenêtre **Versions** : une carte par version publiée (date, taille, notes), avec **Mettre à jour**, **Réinstaller** ou **Revenir à cette version**. Revenir en arrière est aussi simple que mettre à jour ; les réglages sont conservés.
- Après une mise à jour, la fenêtre **Nouveautés** s'affiche une seule fois (notes embarquées dans le programme, sans réseau).
- **Rien n'est installé sans votre clic. Jamais de droits administrateur** (si le dossier n'est pas modifiable, Terminus l'explique) ; aucune télémétrie.
- La recherche automatique fait au plus une requête anonyme vers `api.github.com` toutes les 12 h (User-Agent `Terminus/<version>`, rien qui identifie la machine). Elle se désactive dans Réglages → À propos ; le bouton « Rechercher des mises à jour » reste disponible. Le dépôt doit être public pour que cette requête anonyme fonctionne.
- Avant de remplacer quoi que ce soit : versions stables du dépôt de Terminus uniquement, adresses en https chez GitHub, fichier de la **taille** et du **SHA-256** publiés, exécutable Windows qui annonce **la bonne version**. Sinon rien n'est remplacé et le fichier temporaire est supprimé. L'ancien exe est gardé en `Terminus.exe.old` jusqu'au démarrage suivant.
- Sans fenêtre (scripts, tests) : `Terminus.exe --install-version 1.7.0 [--no-restart] [--out resultat.txt]`.

### Publier une version (pour les mainteneurs)

1. Changer `<Version>` dans `src/Terminus/Terminus.csproj` et créer `release-notes/<version>/en.md` (+ `fr.md`) **avant** de compiler : ces notes sont embarquées dans le programme.
2. Commit, puis étiquette `vX.Y.Z` poussée : le workflow `release.yml` lance les tests, publie l'exe, génère `SHA256SUMS.txt` et `release-notes.json` (`tools/make-release-assets.py`), crée la release en **brouillon**, envoie les trois fichiers, puis la publie.
3. Chaque release doit donc contenir `Terminus.exe`, `SHA256SUMS.txt` et `release-notes.json`. Une version sans `Terminus.exe` est listée comme indisponible.

## Sécurité

- Jamais fermés : System, Registry, smss, csrss, wininit, winlogon, services, lsass, dwm, fontdrvhost, svchost, Terminus lui-même.
- `explorer.exe` : avertissement spécial et confirmation obligatoire.
- Confirmation avant tout arrêt forcé ; PID, nom et heure de démarrage revérifiés sur le même handle avant d'agir (pas de confusion si un PID est réutilisé).
- Terminus tourne en utilisateur normal (`asInvoker`). Le mode administrateur est optionnel, via UAC, jamais silencieux. Aucun pilote noyau.
- Journal local : `%LocalAppData%\Terminus\log.txt`.

## Limites connues (honnêtement)

- **Applications lancées en administrateur** : Windows (UIPI) empêche un programme non élevé de les intercepter ou de les fermer. Terminus propose alors « Relancer en administrateur ».
- **Processus protégés** : Windows refuse l'accès à certains processus, même en administrateur.
- **svchost** : tous protégés ; utilisez la page Services pour agir service par service.
- **Barre des tâches Windows 11** : le clic droit y est identifié via UI Automation, en « meilleur effort ». Si Windows ne fournit pas l'information, Terminus le dit et ne simule rien ; utilisez le raccourci directement sur la fenêtre.
- **Réseau par processus** : seul le nombre de connexions est affiché (le débit par processus exige ETW, donc l'administrateur). **GPU par processus** : non disponible.
- **« À vérifier » n'est pas un antivirus** : ce sont des indices simples, jamais une preuve. Il peut y avoir de faux positifs (un programme non signé légitime lancé depuis Téléchargements) et de faux négatifs. Terminus ne ferme jamais rien automatiquement.
- **Faux processus Windows** : la protection par nom (svchost, lsass…) n'est valable que pour le vrai fichier : dans `System32` et signé. Un homonyme ailleurs (Temp, Téléchargements, même dans `C:\Windows\Temp`) ou non signé est démasqué : il est signalé « À vérifier » et peut être fermé après confirmation. Si le chemin est inconnu, Terminus protège par prudence. Un processus que Windows marque lui-même « critique » reste toujours protégé (l'arrêter provoquerait un écran bleu). Les mêmes règles existent pour Linux et macOS (`systemd`, `init`, `launchd`…), mais Terminus ne tourne que sous Windows.
- **Fermer avec les sous-processus** : l'arrêt est forcé, avec confirmation.
- **Mises à jour** : aucune vérification n'est implémentée.
- **Non inclus** : pilote noyau, capteurs noyau, serveur MCP, SMART des disques.

## Licences

Look : inspiré d'Apple, aux couleurs de GTA VI par défaut — le bleu `#395FCE` et le rose `#FF8395` (thème « Vice », clair ou sombre). Réglages → Thème : Système (suit Windows), Clair ou Sombre ; Réglages → Couleurs : « Vice » ou « Classique » (bleu seul). Cartes arrondies, contrôles segmentés, police Segoe UI Variable. La barre de titre est dessinée par Terminus ; toutes les couleurs sont dans `Views/Skin.cs`.

Mode expert : par défaut Terminus reste simple (applications, programmes en arrière-plan, bouton « Fermer », pas de PID ni de chemins). Les détails techniques — PID, disque et réseau, connexions, historique, services, priorités, règles — apparaissent en activant **Réglages → Mode expert**.

Langues : 12 langues — Français, English, Español, Português (Brasil), Deutsch, Italiano, Русский, Polski, Türkçe, 한국어, 简体中文, 繁體中文. La langue de Windows est choisie au premier lancement ; **Réglages → Apparence → Langue** change tout l'interface immédiatement, sans redémarrer. Les textes sont dans `tools/strings.pipe` (français + anglais) et `tools/lang/<code>.pipe` (autres langues) ; `tools/make-strings.ps1` les assemble dans `Resources/Strings.tsv`, et un test vérifie que chaque langue est complète avec les mêmes `{0}`/`{1}`. Seul le journal d'actions (`log.txt`) reste en français.

Page **Vérifications** : l'état de ce dont Terminus a besoin (version de Windows, clic droit global, raccourci, lancement avec Windows, droits administrateur, dossier de données) avec « Corriger », « Tout appliquer » et « Revérifier ». Rien ne change sans clic. Les Réglages sont rangés en onglets (Apparence, Contrôle, Système, Avancé en mode expert, À propos), avec un indicateur « Enregistré » et « Réinitialiser l'onglet ».

Arrêt forcé : une confirmation est **toujours** demandée (menu, clic droit global, touche Suppr, escalade après la fermeture douce), sans option « ne plus demander ».

Licence de Terminus : [MIT](LICENSE) © 2026 Skyarz.

Interface : [WPF-UI](https://github.com/lepoco/wpfui) (MIT). Terminus s'inspire de l'ergonomie d'Argus, sans reprise de code, de textes ni d'icônes.

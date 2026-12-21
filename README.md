# JellyPulse

**Une page « Pour vous » unifiée (films + séries) et des boutons J'aime / J'adore / Je n'aime pas dans Jellyfin, pour tous les utilisateurs, sans bibliothèque virtuelle ni conteneur externe.**

- Plugin serveur C# / .NET 10 pour **Jellyfin 12.2.x** (`targetAbi 12.2.0.0`)
- Script + CSS légers injectés dans Jellyfin Web **en mémoire** (aucun fichier de `jellyfin-web` n'est modifié)
- Fonctionne avec le **nouveau layout 12.x** (barre du haut / tiroir MUI) et l'ancien layout
- Intégration **Jellyseerr / Overseerr** optionnelle (titres absents du serveur + bouton « Demander »)
- Coexiste avec *Jellyfin Enhanced* (aucun sélecteur, route ou fichier partagé)

---

## Fonctionnalités

| | |
|---|---|
| **Noter sans friction** | 👎 / 👍 / 👍👍 sur chaque affiche de la page *Pour vous* (survol, ou toujours visibles au tactile), sur la fiche détail (à côté de ♥ et ⋮), en tête du menu **⋮** de n'importe quelle carte film/série/saison/épisode, et dans une petite invite après la fin d'un film ou d'un épisode. Cliquer à nouveau sur la note active l'annule. Noter un épisode ou une saison note la série. |
| **3 états** | `Like` (j'aime), `SuperLike` (j'adore, poids ×2), `Dislike` (le titre disparaît des recommandations et ses traits sont légèrement pénalisés). |
| **Favoris natifs** | Option : le ♥ de Jellyfin compte comme `Like`. Les utilisateurs Android TV / Apple TV / Roku / mobile alimentent leurs goûts sans rien installer. |
| **Page « Pour vous »** | Accessible depuis la barre du haut (à côté de *Favoris*), le tiroir latéral et une icône ✦ près de la recherche. Rangées : **Recommandé pour vous**, **Parce que vous avez adoré / aimé / regardé « X »** (1-2 rangées), **À découvrir** (Seerr). Filtres *Tous / Films / Séries* et *Tout / Sur le serveur / Découvrir (Seerr)*, bouton **Rafraîchir** (reshuffle). Pourcentage de correspondance et raison affichés sur chaque carte (« Science-Fiction · Denis Villeneuve »). |
| **Multi-utilisateurs** | Chaque utilisateur ne lit/écrit que ses propres notes et ne voit que les médias auxquels il a accès (droits de bibliothèque et contrôle parental appliqués par Jellyfin). Rien à faire pour un nouveau compte. |
| **Seerr** | Les titres recommandés par TMDb (via Seerr) qui ne sont pas sur le serveur apparaissent avec un bouton **Demander** ; la demande est créée au nom de l'utilisateur Seerr correspondant (quotas et auto-approbation respectés). La clé API ne quitte jamais le serveur. |
| **Admin** | Poids de l'algorithme, sync des favoris, champs Seerr + bouton **Tester**, bouton **Auto-diagnostic** (injection, script actif dans le navigateur, dossier de données, calcul réel de vos recommandations, Seerr). |

---

## Installation

### Depuis le dépôt de plugins (recommandé)

1. **Tableau de bord → Plugins → Gérer les dépôts** (*Manage Repositories*) → **+**
   - Nom : `JellyPulse`
   - URL : `https://raw.githubusercontent.com/S1moxi11/JellyPulse/main/manifest.json`
2. **Catalogue** → *JellyPulse* → **Installer**.
3. **Redémarrer Jellyfin.**
4. Recharger le client web (Ctrl+F5). L'entrée **Pour vous** apparaît dans la barre du haut.
5. Optionnel : **Tableau de bord → Plugins → JellyPulse** pour Seerr et les poids, puis **Lancer l'auto-diagnostic**.

> Le manifeste ne contient une version installable qu'après la première release (voir *Publier une version*).

### Manuelle

Copier `JellyPulse.dll` (dans le zip de la release) vers `<dossier de données>/plugins/JellyPulse_1.0.0.0/`
(Docker officiel : `/config/plugins/JellyPulse_1.0.0.0/`), puis redémarrer Jellyfin.

---

## Architecture

```
JellyPulse/
├── JellyPulse.sln
├── build.yaml                       # métadonnées du plugin (nom, guid, targetAbi 12.2.0.0, net10.0)
├── manifest.json                    # dépôt Jellyfin, mis à jour par la CI à chaque tag
├── scripts/release.py               # version, zip + MD5, mise à jour du manifest (sans dépendance)
├── .github/workflows/build.yml      # build + tests ; sur tag vX.Y.Z : release GitHub + manifest
├── JellyPulse/
│   ├── JellyPulse.csproj            # net10.0, Jellyfin.Controller/Model 12.2.0
│   ├── Plugin.cs                    # BasePlugin + pages de config (IHasWebPages)
│   ├── PluginServiceRegistrator.cs  # injection de dépendances
│   ├── Configuration/
│   │   ├── PluginConfiguration.cs   # poids, options, Seerr
│   │   ├── configPage.html          # page admin
│   │   └── configPage.js            # contrôleur (sauvegarde, test Seerr, auto-diagnostic)
│   ├── Api/
│   │   ├── JellyPulseController.cs  # /JellyPulse/* (REST)
│   │   └── Models/ApiModels.cs      # DTO
│   ├── Models/Feedback.cs           # FeedbackType, entrées, document par utilisateur
│   ├── Storage/
│   │   ├── IFeedbackStore.cs
│   │   └── JsonFeedbackStore.cs     # 1 fichier JSON par utilisateur, écriture atomique
│   ├── Services/
│   │   ├── RecommendationEngine.cs  # algorithme pur (testé)
│   │   ├── RecommendationService.cs # profil, cache par utilisateur, composition des rangées
│   │   ├── ItemFeatureCache.cs      # traits des titres (genres, tags, studios, personnes)
│   │   ├── SeerrClient.cs           # API Seerr v1
│   │   ├── LibraryEventsService.cs  # invalidation des caches (favoris, lectures, métadonnées)
│   │   ├── PendingRatingTracker.cs  # invite de fin de lecture
│   │   └── TmdbGenres.cs, UserModel.cs, ItemFeatures.cs
│   ├── ScheduledTasks/RefreshRecommendationsTask.cs  # tâche quotidienne (04:00)
│   └── Web/
│       ├── ScriptInjectionMiddleware.cs  # ajoute <script>/<link> à index.html à la volée
│       ├── InjectionDiagnostics.cs
│       └── ClientScript/jellypulse.js|.css
└── JellyPulse.Tests/                # tests unitaires du moteur
```

### Comment le script arrive dans le client web

Un `IStartupFilter` place un middleware devant le pipeline de Jellyfin. Quand le navigateur demande
`/web/` ou `/web/index.html` (base URL gérée), la réponse est lue en mémoire et deux balises sont ajoutées avant `</body>` :
`/JellyPulse/ClientStyle` et `/JellyPulse/ClientScript`. Aucun fichier n'est écrit : ça marche avec une image Docker en
lecture seule et survit aux mises à jour de Jellyfin. Désactivable dans la config.

La page *Pour vous* vit à `#/jellypulse` : le routeur de Jellyfin Web y affiche sa page « introuvable » dans le layout normal
(en-tête, tiroir, fond), que le script masque et remplace par la page JellyPulse.

### Stockage

```
<données>/plugins/configurations/JellyPulse/data/users/<userId>.json     (Docker : /config/plugins/configurations/JellyPulse/data/…)
```

```json
{
  "SchemaVersion": 1,
  "UserId": "df9e12ca-…",
  "Items": {
    "d8266466-…": { "ItemId": "d8266466-…", "Type": "SuperLike", "UpdatedUtc": "2026-12-21T18:31:02Z", "Name": "Interstellar", "ItemType": "Movie" }
  },
  "External": {
    "movie:1004": { "TmdbId": 1004, "MediaType": "movie", "Type": "Dislike", "Name": "Sunshine" }
  }
}
```

> Pourquoi pas `/config/plugins/JellyPulse/data/` ? Jellyfin considère **chaque dossier de `/plugins`** comme une installation
> de plugin : un dossier `JellyPulse` serait vu comme une « ancienne version » de JellyPulse et risquerait d'être supprimé lors
> d'une mise à jour. `plugins/configurations` est le dossier prévu pour les données de plugins.

JSON plutôt que SQLite : quelques Ko par utilisateur, lisible, sauvegardable, aucune dépendance native. Les fichiers sont en
mémoire après la première lecture ; les écritures sont sérialisées par utilisateur et atomiques (fichier temporaire + renommage).
Les données des utilisateurs supprimés sont nettoyées par la tâche planifiée.

### Algorithme

1. **Vecteur de chaque titre** (films et séries que l'utilisateur peut voir) : genres, tags/mots-clés TMDb, studios/chaînes,
   réalisateurs, scénaristes/créateurs, 6 premiers acteurs. Chaque famille a un poids réglable, divisé par √(nombre d'éléments)
   pour qu'une longue liste de tags ne domine pas, et multiplié par un **IDF** (un trait rare comme « Denis Villeneuve » pèse plus
   que « Drame »).
2. **Profil de goûts** = Σ poids × vecteur normalisé, sur :
   - `SuperLike` (3.0), `Like` et favoris natifs (1.5),
   - historique : films vus, séries dont des épisodes ont été vus (pleine force à partir de 4 épisodes), avec **demi-vie** de 180 jours,
   - `Dislike` (−1.0) : pénalise les traits similaires.
3. **Score** = 85 % similarité cosinus (profil, titre) normalisée + 15 % note communautaire.
4. **Exclusions** : titres déjà notés, films vus ou en cours, séries commencées (option).
5. **Diversité** : sélection MMR (pas 10 fois la même saga). **Rafraîchir** ajoute un bruit contrôlé (25 %) sur un vivier plus large.
6. **Parce que vous avez adoré X** : similarité avec un seul titre (SuperLike récents d'abord, puis Like, favoris, puis titres vus).
7. **À découvrir (Seerr)** : recommandations TMDb des titres que vous aimez le plus, agrégées (un titre recommandé par plusieurs de
   vos coups de cœur monte), + affinité de genres avec votre profil + note TMDb ; sans ce qui est déjà sur le serveur ni vos dislikes.
8. **Démarrage à froid** : « Populaire sur ce serveur » (note + ajouts récents) et une invite à noter quelques titres.

**Cache** : le modèle de chaque utilisateur est gardé en mémoire (6 h par défaut) et recalculé à la demande après une note, un
favori ou une lecture terminée ; la tâche *Refresh "For You" recommendations* (Tableau de bord → Tâches planifiées, 04:00) précalcule
tout le monde. Les filtres et le reshuffle recomposent la page sans recalcul.

---

## API REST

Toutes les routes exigent une session Jellyfin, sauf `ClientScript` / `ClientStyle` (publics, aucun secret).

| Méthode | Route | Description |
|---|---|---|
| GET | `/JellyPulse/Recommendations?type=all\|movie\|series&source=all\|local\|discover&seed=0&lang=fr&refresh=false[&userId=]` | Page *Pour vous* de l'utilisateur connecté (`userId` d'un autre : admin seulement) |
| GET | `/JellyPulse/Feedback/{itemId}` | État (`Type`, `FromFavorite`, `Eligible`) ; épisode/saison → série |
| GET | `/JellyPulse/Feedback` | Toutes mes notes (export) |
| POST | `/JellyPulse/Feedback` | `{ "ItemId": "…", "Type": "Like\|SuperLike\|Dislike\|None" }` ou `{ "TmdbId": 123, "MediaType": "movie\|tv", "Type": … }` |
| POST | `/JellyPulse/Request` | `{ "TmdbId": 123, "MediaType": "movie\|tv" }` → demande Seerr |
| GET | `/JellyPulse/PendingRating` | Titre terminé à l'instant et pas encore noté (invite de fin de lecture) |
| GET | `/JellyPulse/ClientConfig` | Réglages utiles au client (sans secret) |
| GET | `/JellyPulse/Diagnostics` | Auto-diagnostic (admin) |
| POST | `/JellyPulse/Seerr/Test` | Test URL + clé (admin) |
| POST | `/JellyPulse/Cache/Clear` | Vide les caches (admin, appelé après sauvegarde de la config) |

---

## Build local

Prérequis : [.NET SDK 10](https://dotnet.microsoft.com/download) et Python 3.

```bash
dotnet test JellyPulse.sln -c Release
```

```bash
dotnet publish JellyPulse/JellyPulse.csproj -c Release -o publish
```

```bash
python3 scripts/release.py package --version 1.0.0.0 --publish-dir publish --out dist
```

Le zip `dist/jellypulse_1.0.0.0.zip` contient `JellyPulse.dll` + `meta.json`. Pour tester sur un serveur, copier
`publish/JellyPulse.dll` dans `<données>/plugins/JellyPulse_1.0.0.0/` et redémarrer Jellyfin.

## Publier une version

Le workflow `.github/workflows/build.yml` compile et teste à chaque push. Sur un tag `vX.Y.Z` il crée la release GitHub avec
`jellypulse_X.Y.Z.0.zip`, calcule le MD5 et ajoute la version en tête de `manifest.json` sur `main`.

1. La branche `main` doit exister et contenir ce code (fusionner la branche de travail).
2. Dans *Settings → Actions → General → Workflow permissions*, choisir **Read and write permissions** (la CI pousse `manifest.json`).
3. Mettre à jour `version` / `changelog` dans `build.yaml` si besoin, puis :

```bash
git checkout main
```

```bash
git pull
```

```bash
git tag v1.0.0
```

```bash
git push origin v1.0.0
```

Quelques minutes plus tard, Jellyfin (dépôt ajouté plus haut) propose la version.

---

## Compatibilité et limites

- **Jellyfin Web, Jellyfin Media Player, appli Android mobile** (elles chargent le client web du serveur) : tout fonctionne.
- **Applis natives TV** (Android TV, Apple TV/Swiftfin, Roku…) : pas de page ni de bouton (pas d'injection possible) ; le ♥ natif
  nourrit les goûts si l'option de synchronisation est active, et la page reste disponible depuis un navigateur.
- **Jellyfin Enhanced** : aucune collision (préfixe `jp-` partout, route `#/jellypulse` dédiée). JellyPulse peut aussi être chargé
  par *JavaScript Injector* : désactiver alors l'injection et charger `/JellyPulse/ClientScript` + `/JellyPulse/ClientStyle`.
- **Reverse proxy** : si votre proxy met `index.html` en cache ou impose une `Content-Security-Policy`, autoriser `image.tmdb.org`
  dans `img-src` pour les affiches Seerr.
- L'URL Seerr doit être joignable **depuis le serveur Jellyfin** (pas depuis le navigateur).

## Dépannage

- **Pas d'entrée « Pour vous »** : Ctrl+F5 ; Tableau de bord → Plugins → JellyPulse → *Lancer l'auto-diagnostic*
  (« index.html patched » doit être > 0 et « script running here: yes »).
- **Recommandations peu pertinentes** : noter 5-10 titres variés ; vérifier que les métadonnées (genres, acteurs) sont présentes.
- **Après modification des poids** : la sauvegarde vide les caches automatiquement.
- Journaux : lignes préfixées `JellyPulse:` dans les logs Jellyfin.

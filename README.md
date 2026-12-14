# ShowSequencer 0.2

Plugin Dalamud basé sur https://github.com/goatcorp/SamplePlugin.
Licence d'origine conservée dans LICENSE.md.

## Compiler et charger

Prérequis : SDK .NET 10, XIVLauncher et Dalamud compatibles avec
Dalamud.NET.Sdk 15.0.0. Lancer le jeu avec Dalamud au moins une fois.

Depuis le dossier ShowSequencer :

```powershell
dotnet build ShowSequencer/ShowSequencer.csproj -c Release
```

Si nécessaire, définir DALAMUD_HOME vers le dossier contenant Dalamud.dll.
Ajouter la DLL produite, ShowSequencer.dll, aux Dev Plugin Locations de
/xlsettings, puis activer le plugin dans /xlplugins.
Ouvrir avec `/showsequencer`. `/showsequencer stop` arrête la lecture.

## Édition et lancement

Les tableaux Shows et Séquences permettent de choisir quoi éditer.
Les champs de création sont indépendants des champs de renommage.
Les messages sont affichés dans un tableau N° / Temps / Texte / Actions.
Chaque message dispose d'un champ multiligne (Entrée pour un retour à la ligne),
de flèches pour monter/descendre son texte et d'une corbeille.
Les flèches conservent les horaires des lignes. Le bouton d'ajout est en
fin de tableau : premier message à 0, puis nouvel horaire à dernier temps + 5 s.
Les nouveaux messages ont un texte vide.

Les temps sont des positions depuis le début de la séquence :

- `0` : 0 ms.
- `0.13` ou `0,13` : 130 ms.
- `1:17.547` : 77 547 ms.

Le stockage reste en millisecondes entières. La saisie se valide en quittant
le champ, en changeant de sélection/onglet ou en fermant la fenêtre.
Une syntaxe incorrecte est refusée : la dernière valeur est rétablie.
Une valeur syntaxiquement valide est conservée et enregistrée même si elle
viole une contrainte (intervalle inférieur à 2 s, temps négatif, au-delà de
7 jours). L'erreur reste près de la ligne ; le lancement est désactivé jusqu'à
correction. Aucun ajustement automatique des autres horaires.

Le texte est envoyé tel quel, commande de canal comprise. Un champ multiligne
reste un seul message : ses retours à la ligne deviennent des espaces au moment
de l'envoi. La mise en forme d'édition reste conservée dans le JSON.
Un message vide, contenant un caractère nul ou dépassant 500 octets UTF-8
(après cette conversion) empêche le lancement. L'erreur apparaît sous son texte.

Dans l'onglet Lancement, choisir un show puis une séquence. Une seule joue
à la fois. Le compteur envoyé/total est placé à côté d'Arrêter la séquence.
La lecture continue si la fenêtre est fermée ; elle s'arrête à la déconnexion,
au déchargement du plugin ou en cas d'erreur d'envoi. Elle ne reprend jamais
seule à la reconnexion. L'édition est désactivée pendant la lecture.

Le moteur utilise IFramework.Update et un chronomètre monotone. Après un
ralentissement, il maintient au moins 2 s entre les envois réels ; les suivants
peuvent être retardés. « Transmis » n'est pas un accusé de réception du serveur.

## Fichiers et migration

Dans le répertoire de configurations de Dalamud (généralement
`%APPDATA%/XIVLauncher/pluginConfigs`) :

- `ShowSequencer.json` : paramètres généraux et version du stockage.
- `ShowSequencer/shows/<identifiant>.json` : un fichier par show, contenant
  son nom, ses séquences et leurs messages, ainsi que l'identifiant et l'ordre
  utilisés par le stockage.

Au premier chargement, les shows de l'ancienne configuration sont transférés
automatiquement. Le fichier général n'est réécrit qu'après l'écriture de tous
les shows. Cette migration peut être réessayée après interruption sans créer
de doublons. Les identifiants évitent les collisions de noms et permettent de
renommer un show sans renommer son fichier. L'ordre des shows est conservé.

Les sauvegardes remplacent atomiquement chaque JSON. Un fichier invalide est
signalé et laissé intact ; il n'empêche pas de charger les autres shows.
Une suppression dans l'éditeur supprime le fichier du show connu concerné.
Pour modifier des JSON à la main, désactiver le plugin avant la modification,
puis le recharger pour relire les fichiers.

## Importer / exporter

Utiliser Importer un show et Exporter le show dans l'éditeur. Ils ouvrent le
sélecteur de fichiers de Dalamud (solution de repli au dialogue Windows natif).

L'import lit un JSON de show et crée un show indépendant. Deux imports portant
le même nom n'écrasent pas les shows existants. Un JSON incomplet ou d'un autre
type est refusé avec un message ; les erreurs de temps/texte restent importables
pour permettre leur correction dans l'éditeur. La limite d'import est de 16 Mio.

L'export propose le nom du show avec l'extension .json et demande confirmation
avant de remplacer un fichier existant. Il exporte tout le show, y compris les
séquences en cours de correction. Choisir un dossier de partage/export extérieur
au dossier shows ; les fichiers de travail et le JSON général sont protégés.

## Vérification

Compilation Release réalisée avec le SDK .NET 10 et les bibliothèques Dalamud :
0 erreur, 0 avertissement.

Les tests de logique/stockage peuvent être lancés sans le client :

```powershell
dotnet run --project Tests/ShowSequencer.Tests.csproj -c Release
```

Ils vérifient la syntaxe des temps et leurs limites numériques, les contraintes,
le blocage de lecture, les champs multilignes, la taille UTF-8, la migration
réessayable, l'exclusion des shows du JSON général, les sauvegardes, l'ordre,
l'import/export et la préservation des fichiers corrompus.
Les tests de base utilisent uniquement une interface de configuration de test ;
la compilation du plugin vérifie séparément les vraies API Dalamud.

Le test de la fenêtre, du sélecteur de fichiers et des envois dans FFXIV reste
à effectuer en jeu. Vérifier notamment un import/export aller-retour, l'annulation
et le remplacement d'un export, puis un temps invalide en syntaxe et un horaire
valide mais trop proche d'un autre message.

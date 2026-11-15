using System.Text.Json;
using System.Text.Json.Serialization;

namespace GestionMagasin.Application.Impression;

/// <summary>Sorte d'imprimante sur laquelle sortent les étiquettes.</summary>
public enum TypeImprimanteEtiquettes
{
    /// <summary>
    /// Imprimante d'étiquettes (Xprinter, TSC, Zebra…) : elle repère elle-même
    /// chaque étiquette, et l'impression passe par son pilote Windows.
    /// </summary>
    Etiquettes,

    /// <summary>
    /// Imprimante de tickets de 58 mm garnie d'un rouleau d'étiquettes : elle
    /// ne voit pas les étiquettes, le logiciel compte lui-même l'avance.
    /// </summary>
    Tickets58,

    /// <summary>Imprimante de tickets de 80 mm garnie d'un rouleau d'étiquettes.</summary>
    Tickets80
}

/// <summary>
/// Réglages de l'imprimante d'étiquettes code-barres d'un poste.
///
/// Comme ceux de l'imprimante de tickets, ils appartiennent au poste :
/// l'imprimante est branchée sur cet ordinateur, sous le nom que Windows lui
/// a donné ici. Ils sont enregistrés dans le dossier de l'utilisateur, pas
/// dans la base.
/// </summary>
public sealed record ReglagesEtiquettes
{
    /// <summary>Largeur des étiquettes du magasin.</summary>
    public const int LargeurParDefaut = 40;

    /// <summary>Hauteur des étiquettes du magasin : des étiquettes de 40 × 20 mm.</summary>
    public const int HauteurParDefaut = 20;

    public const int DimensionMinimale = 20;

    public const int DimensionMaximale = 110;

    /// <summary>
    /// Version du fichier des réglages. La première retenait 40 × 30 mm,
    /// l'ancienne taille proposée d'office ; le magasin utilise des
    /// étiquettes de 40 × 20.
    /// </summary>
    public const int VersionActuelle = 9;

    /// <summary>Version du fichier relu ; zéro pour un fichier d'avant la numérotation.</summary>
    public int Version { get; init; }

    /// <summary>Nom de l'imprimante d'étiquettes tel que Windows le connaît.</summary>
    public string? NomImprimante { get; init; }

    /// <summary>Largeur d'une étiquette, en millimètres.</summary>
    public int LargeurMm { get; init; } = LargeurParDefaut;

    /// <summary>Hauteur d'une étiquette, en millimètres, sans l'espace entre deux étiquettes.</summary>
    public int HauteurMm { get; init; } = HauteurParDefaut;

    /// <summary>Imprime le prix de vente sur l'étiquette.</summary>
    public bool AfficherPrix { get; init; } = true;

    /// <summary>Imprime le nom du magasin en tête d'étiquette.</summary>
    public bool AfficherMagasin { get; init; } = true;

    /// <summary>
    /// Imprime la taille et la couleur. Retirées d'office : sur une étiquette
    /// de 40 × 20, le magasin préfère un prix bien lisible.
    /// </summary>
    public bool AfficherDetail { get; init; }

    /// <summary>Sorte d'imprimante ; rien tant qu'elle est devinée d'après son nom.</summary>
    public TypeImprimanteEtiquettes? Type { get; init; }

    /// <summary>
    /// Espace entre deux étiquettes du rouleau, en millimètres. Une
    /// imprimante de tickets ne le voit pas : il faut le lui dire, au
    /// dixième près, sinon chaque étiquette glisse un peu plus que la
    /// précédente.
    /// </summary>
    public double EspaceMm { get; init; } = EspaceParDefaut;

    /// <summary>
    /// Imprimante de tickets : décalage de l'impression vers la droite (positif)
    /// ou la gauche (négatif), en millimètres, à partir du milieu de la tête.
    /// Rien tant qu'il n'a pas été réglé : voir <see cref="DecalageHorizontalEffectifMm"/>.
    /// </summary>
    public double? DecalageHorizontalMm { get; init; }

    /// <summary>
    /// Imprimante de tickets : le texte de chaque étiquette remonte (positif)
    /// ou descend (négatif) d'autant de millimètres — le réglage choisi par le
    /// magasin, retenu tel quel et affiché tel quel d'une impression à
    /// l'autre. Rien tant qu'il n'a pas été réglé.
    ///
    /// Le texte ne bouge pas dans l'étiquette : c'est le papier qui est
    /// recalé, une fois, à l'impression qui suit un changement (voir
    /// <see cref="DecalageContenuAppliqueMm"/>). Toutes les étiquettes
    /// sortent ainsi pareilles, à la même taille et au même endroit.
    /// </summary>
    public double? DecalageContenuMm { get; init; }

    /// <summary>
    /// Déplacement du texte déjà obtenu en recalant le papier. Tant qu'il
    /// diffère du réglage, l'impression suivante commence par avancer le
    /// papier de la différence, une seule fois.
    /// </summary>
    public double DecalageContenuAppliqueMm { get; init; }

    /// <summary>Déplacement que les versions 5 et 6 appliquaient d'office sur une imprimante de tickets.</summary>
    private const double AncienDecalageTickets = 3.0;

    /// <summary>
    /// Plus grand déplacement du texte retenu, vers le haut ou vers le bas.
    /// Seul l'écart avec le déplacement déjà obtenu compte, ramené au pas :
    /// la borne est large, pour que ▲ et ▼ ne se bloquent jamais.
    /// </summary>
    public const double DecalageContenuMaximal = 40.0;

    /// <summary>
    /// Remontée constatée sur la R58P du magasin, réglages de la version 5 ou 6
    /// en place : sur la dernière série photographiée, le haut du texte
    /// tombait 7 à 8 mm sous le bord de l'étiquette, et les chiffres du code
    /// sur l'étiquette suivante.
    /// </summary>
    private const double RemonteeConstatee = 8.0;

    /// <summary>Déplacement du texte réglé ; zéro tant qu'il ne l'a pas été.</summary>
    [JsonIgnore]
    public double DecalageContenuEffectifMm => DecalageContenuMm ?? 0;

    /// <summary>
    /// Décalage appliqué : celui réglé, sinon aucun — l'étiquette au milieu de
    /// la tête. Le rouleau de 40 mm, plus étroit que le logement d'une
    /// imprimante de 58 mm, n'y a pas de place fixe : un décalage d'office de
    /// 5 mm, mesuré un jour, faisait sortir l'étiquette 4 mm trop à gauche le
    /// lendemain, le rouleau recentré.
    /// </summary>
    [JsonIgnore]
    public double DecalageHorizontalEffectifMm => DecalageHorizontalMm ?? 0;

    /// <summary>
    /// Espace entre deux étiquettes, tel que l'imprimante le parcourt : celui
    /// retenu par le magasin, essai fait, sur sa 617-R58P garnie de rouleaux
    /// de 40 × 20. C'est la valeur de départ d'un nouveau poste ; un espace
    /// réglé sur un poste y est gardé, mises à jour comprises.
    /// </summary>
    public const double EspaceParDefaut = 2.8;

    /// <summary>Espace que la version 8 avait imposé d'office.</summary>
    private const double EspaceDeLaVersion8 = 2.9;

    /// <summary>Espaces d'office des versions précédentes, retenus sans avoir été choisis.</summary>
    private static readonly double[] AnciensEspaces = [2.0, 3.0, 3.2, 3.4];



    /// <summary>Sorte d'imprimante retenue, ou devinée d'après son nom.</summary>
    [JsonIgnore]
    public TypeImprimanteEtiquettes TypeEffectif => Type ?? Deviner(NomImprimante);

    /// <summary>Vrai quand les étiquettes sortent d'une imprimante de tickets.</summary>
    [JsonIgnore]
    public bool SurImprimanteDeTickets => TypeEffectif != TypeImprimanteEtiquettes.Etiquettes;

    /// <summary>
    /// Sorte d'imprimante d'après son nom : « POS-58 R58P » est une imprimante
    /// de tickets de 58 mm, « Xprinter XP-365B » une imprimante d'étiquettes.
    /// </summary>
    public static TypeImprimanteEtiquettes Deviner(string? nomImprimante) =>
        !PropositionImprimante.EstImprimanteDeCaisse(nomImprimante)
            ? TypeImprimanteEtiquettes.Etiquettes
            : PropositionImprimante.LargeurSupposee(nomImprimante!) == LargeurRouleau.Rouleau80
                ? TypeImprimanteEtiquettes.Tickets80
                : TypeImprimanteEtiquettes.Tickets58;

    /// <summary>Vrai lorsqu'une imprimante d'étiquettes a été choisie sur ce poste.</summary>
    [JsonIgnore]
    public bool EstConfiguree => !string.IsNullOrWhiteSpace(NomImprimante);

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    /// <summary>Met les réglages sous forme de texte, pour le fichier du poste.</summary>
    public string VersJson() => JsonSerializer.Serialize(Normaliser(), Options);

    /// <summary>
    /// Relit les réglages du poste. Un fichier absent ou abîmé rend les
    /// réglages d'origine plutôt qu'une erreur.
    /// </summary>
    public static ReglagesEtiquettes DepuisJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new ReglagesEtiquettes();
        }

        // Un essai d'un jour, un « mode étiquettes » en commandes TSPL, a pu
        // rester retenu : la 617-R58P du magasin ne les comprend pas et les
        // imprime en caractères au hasard. Ce poste revient à l'imprimante de
        // tickets, sans perdre ses autres réglages.
        json = json.Replace("\"ModeEtiquettes58\"", "\"Tickets58\"", StringComparison.Ordinal);

        try
        {
            var lus = JsonSerializer.Deserialize<ReglagesEtiquettes>(json, Options) ?? new ReglagesEtiquettes();

            // 40 × 30 était la taille proposée d'office par la première
            // version, retenue telle quelle à la première impression : sur les
            // étiquettes de 40 × 20 du magasin, chaque impression débordait
            // sur l'étiquette suivante. Une taille choisie depuis est gardée.
            if (lus.Version < 2 && lus is { LargeurMm: 40, HauteurMm: 30 })
            {
                lus = lus with { HauteurMm = HauteurParDefaut };
            }

            // 2 mm, 3 mm, 3,4 mm puis 3,2 mm étaient les espaces d'office des
            // versions précédentes, retenus sans avoir été choisis.
            if (lus.Version < 8 && AnciensEspaces.Any(ancien => Math.Abs(lus.EspaceMm - ancien) < 0.05))
            {
                lus = lus with { EspaceMm = EspaceParDefaut };
            }

            // La version 8 imposait 2,9 mm à tous les postes ; un autre espace
            // y a été choisi par le magasin, et il est gardé.
            if (lus.Version == 8 && Math.Abs(lus.EspaceMm - EspaceDeLaVersion8) < 0.05)
            {
                lus = lus with { EspaceMm = EspaceParDefaut };
            }

            // Les versions 5 et 6 recalaient le papier sans repère : sur la
            // R58P du magasin, le texte en est resté 8 mm trop bas. Il remonte
            // d'autant, une fois, à l'impression qui suit. Ce qui dépasse la
            // borne est pris sur le déplacement déjà obtenu, pour que la
            // remontée soit entière.
            if (lus.Version is 5 or 6 && lus.SurImprimanteDeTickets)
            {
                lus = lus with
                {
                    DecalageContenuMm = (lus.DecalageContenuMm ?? AncienDecalageTickets) + RemonteeConstatee
                };
            }


            return lus.Normaliser();
        }
        catch (JsonException)
        {
            return new ReglagesEtiquettes();
        }
    }

    /// <summary>Ramène chaque valeur dans ce que le logiciel sait imprimer.</summary>
    public ReglagesEtiquettes Normaliser() => this with
    {
        Version = VersionActuelle,
        NomImprimante = string.IsNullOrWhiteSpace(NomImprimante) ? null : NomImprimante.Trim(),
        LargeurMm = Math.Clamp(LargeurMm, DimensionMinimale, DimensionMaximale),
        HauteurMm = Math.Clamp(HauteurMm, DimensionMinimale, DimensionMaximale),
        Type = Type is { } type && Enum.IsDefined(type) ? type : null,
        EspaceMm = Borner(EspaceMm, 0, 10, EspaceParDefaut),
        DecalageHorizontalMm = DecalageHorizontalMm is { } horizontal ? Borner(horizontal, -20, 20, 0) : null,
        DecalageContenuMm = DecalageContenuMm is { } contenu
            ? Borner(contenu, -DecalageContenuMaximal, DecalageContenuMaximal, 0)
            : null,
        DecalageContenuAppliqueMm = Borner(
            DecalageContenuAppliqueMm, -DecalageContenuMaximal, DecalageContenuMaximal, 0)
    };

    /// <summary>Valeur au dixième de millimètre, dans ses bornes ; la valeur d'origine si elle est illisible.</summary>
    private static double Borner(double valeur, double minimum, double maximum, double origine) =>
        double.IsFinite(valeur) ? Math.Round(Math.Clamp(valeur, minimum, maximum), 1) : origine;
}

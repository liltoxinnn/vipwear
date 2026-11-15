using GestionMagasin.Application.Common;
using GestionMagasin.Domain.Common;
using ZXing.OneD;

namespace GestionMagasin.Application.Impression;

/// <summary>Article à étiqueter.</summary>
/// <param name="Nom">Nom du produit.</param>
/// <param name="Detail">Taille et couleur.</param>
/// <param name="Prix">Prix de vente.</param>
/// <param name="CodeBarres">Code scanné en caisse.</param>
public sealed record ArticleEtiquette(string Nom, string Detail, decimal Prix, string CodeBarres);

/// <summary>Format du code-barres dessiné sur l'étiquette.</summary>
public enum FormatCodeBarres
{
    /// <summary>EAN-13 : les codes du magasin et ceux des articles du commerce.</summary>
    Ean13,

    /// <summary>Code 128 : tout autre code saisi à la main, lettres comprises.</summary>
    Code128
}

/// <summary>Barre noire, en points de l'imprimante.</summary>
public sealed record BarreEtiquette(int X, int Y, int Largeur, int Hauteur);

/// <summary>Position d'un texte dans sa case.</summary>
public enum AlignementTexte
{
    Centre,
    Gauche,
    Droite
}

/// <summary>
/// Texte posé dans la case qui va de <paramref name="X"/> à
/// <paramref name="X"/> + <paramref name="Largeur"/>, son haut à
/// <paramref name="Haut"/>. Trop long pour la case, il rapetisse un peu au
/// dessin, puis se termine par des points de suspension.
/// </summary>
/// <param name="Corps">Corps du texte, en points de l'imprimante.</param>
public sealed record TexteEtiquette(
    string Texte,
    int X,
    int Haut,
    int Largeur,
    int Corps,
    bool Gras,
    AlignementTexte Alignement = AlignementTexte.Centre);

/// <summary>Étiquette prête à dessiner : tout y est exprimé en points de l'imprimante.</summary>
public sealed record MiseEnPageEtiquette(
    int Largeur,
    int Hauteur,
    FormatCodeBarres Format,
    int PointsParModule,
    IReadOnlyList<TexteEtiquette> Textes,
    IReadOnlyList<BarreEtiquette> Barres);

/// <summary>Étiquette qu'il est impossible d'imprimer, expliquée en français.</summary>
public sealed class EtiquetteImpossibleException(string message) : Exception(message);

/// <summary>
/// Mise en page d'une étiquette code-barres de vêtement : nom du magasin,
/// article, taille et couleur, prix, puis le code-barres et ses chiffres.
///
/// Tout est calculé en points de l'imprimante, et chaque barre a une largeur
/// d'un nombre entier de points. C'est ce qui rend le code lisible par la
/// douchette : une barre de 2,6 points serait imprimée tantôt sur 2, tantôt
/// sur 3, et le code deviendrait illisible.
/// </summary>
public static class CompositionEtiquette
{
    /// <summary>Résolution de presque toutes les imprimantes d'étiquettes thermiques.</summary>
    public const int ResolutionCourante = 203;

    /// <summary>Hauteur d'une ligne, rapportée au corps du texte.</summary>
    private const double Interligne = 1.2;

    /// <summary>Marge blanche autour de l'étiquette : une étiquette est rarement posée au dixième de millimètre.</summary>
    private const double MargeMm = 1.0;

    /// <summary>
    /// Marge du haut et du bas sur une imprimante de tickets. Elle ne voit
    /// pas les étiquettes : d'une série à l'autre, l'impression peut tomber
    /// un millimètre plus haut ou plus bas. Avec deux millimètres de blanc, le
    /// code-barres et ses chiffres restent sur l'étiquette.
    /// </summary>
    private const double MargeVerticaleTicketsMm = 2.0;

    /// <summary>
    /// Largeur maximale d'un module (la barre la plus fine). Au-delà, le code
    /// s'élargit sans se lire mieux, et prend la place du texte.
    /// </summary>
    private const double ModuleMaximalMm = 0.42;

    /// <summary>Hauteur des barres visée : une douchette lit sans peine à partir de là.</summary>
    private const double BarresConfortablesMm = 6.5;

    /// <summary>En dessous, la douchette doit être tenue bien droite : on n'y descend qu'en dernier recours.</summary>
    private const double BarresMinimalesMm = 4.5;

    /// <summary>Au-delà, les barres plus hautes n'apportent rien : l'espace restant est réparti en haut et en bas.</summary>
    private const double BarresMaximalesMm = 15;

    private const double CorpsMinimalMm = 1.4;

    /// <summary>Part de la ligne laissée à la taille et à la couleur, quand le prix la partage.</summary>
    private const double PartGauche = 0.58;

    private enum Disposition
    {
        /// <summary>Une information par ligne, prix en grand.</summary>
        Etagee,

        /// <summary>Taille, couleur et prix sur une même ligne.</summary>
        Compacte
    }

    private sealed record Cellule(string Texte, double Mm, bool Gras);

    private sealed record Rangee(IReadOnlyList<Cellule> Cellules);

    /// <summary>Compose l'étiquette d'un article.</summary>
    /// <param name="article">Article à étiqueter.</param>
    /// <param name="nomMagasin">Nom imprimé en tête, si les réglages le demandent.</param>
    /// <param name="symboleDevise">Symbole de la devise du prix.</param>
    /// <param name="reglages">Dimensions et contenu de l'étiquette.</param>
    /// <param name="pointsParPouce">Résolution de l'imprimante.</param>
    /// <exception cref="EtiquetteImpossibleException">Code illisible ou étiquette trop petite.</exception>
    public static MiseEnPageEtiquette Composer(
        ArticleEtiquette article,
        string? nomMagasin,
        string? symboleDevise,
        ReglagesEtiquettes reglages,
        int pointsParPouce = ResolutionCourante)
    {
        ArgumentNullException.ThrowIfNull(article);
        ArgumentNullException.ThrowIfNull(reglages);

        reglages = reglages.Normaliser();

        if (pointsParPouce is < 100 or > 1200)
        {
            pointsParPouce = ResolutionCourante;
        }

        var parMm = pointsParPouce / 25.4;
        int Points(double mm) => (int)Math.Round(mm * parMm);
        static int HauteurLigne(int corps) => (int)Math.Ceiling(corps * Interligne);

        var largeur = Points(reglages.LargeurMm);
        var hauteur = Points(reglages.HauteurMm);
        var marge = Math.Max(2, Points(MargeMm));
        var margeVerticale = reglages.SurImprimanteDeTickets ? Points(MargeVerticaleTicketsMm) : marge;
        var interieur = largeur - 2 * marge;

        // --- Code-barres : largeur des modules -----------------------------
        var code = article.CodeBarres?.Trim() ?? string.Empty;
        var (format, modules) = Motif(code);

        // Zones blanches de part et d'autre, que la douchette exige. Celle de
        // gauche d'un EAN-13 accueille son premier chiffre.
        var (zoneGauche, zoneDroite) = format == FormatCodeBarres.Ean13 ? (11, 7) : (10, 10);

        var module = Math.Min(largeur / (modules.Length + zoneGauche + zoneDroite), interieur / modules.Length);
        module = Math.Min(module, Math.Max(1, (int)Math.Floor(ModuleMaximalMm * parMm)));

        if (module < 1)
        {
            throw new EtiquetteImpossibleException(
                $"Le code-barres « {code} » est trop long pour une étiquette de {reglages.LargeurMm} mm de " +
                "large. Choisissez une étiquette plus large dans Paramètres, onglet Étiquettes, ou laissez " +
                "le logiciel attribuer à l'article un code du magasin, plus court.");
        }

        // --- Lignes de texte -----------------------------------------------
        const double chiffresMm = 1.7;
        var espace = Math.Max(1, Points(0.5));
        var prix = reglages.AfficherPrix ? FormaterPrix(article.Prix, symboleDevise) : null;
        var magasin = reglages.AfficherMagasin && !string.IsNullOrWhiteSpace(nomMagasin) ? nomMagasin.Trim() : null;

        // Les dispositions sont essayées de la plus aérée à la plus serrée.
        // Une étiquette haute empile tout ; une étiquette basse — 40 × 20,
        // la plus courante sur les vêtements — met la taille, la couleur et
        // le prix sur une même ligne, pour laisser au code-barres la hauteur
        // dont la douchette a besoin. Le nom du magasin, s'il est demandé,
        // n'est sacrifié qu'en dernier ; l'article, son prix et le code
        // restent toujours.
        (Disposition Disposition, double Echelle, bool AvecMagasin)[] essais =
        [
            (Disposition.Etagee, 1.0, true),
            (Disposition.Etagee, 0.9, true),
            (Disposition.Compacte, 1.0, true),
            (Disposition.Compacte, 0.9, true),
            (Disposition.Etagee, 0.9, false),
            (Disposition.Compacte, 1.0, false),
            (Disposition.Compacte, 0.9, false),
            (Disposition.Compacte, 0.8, false)
        ];

        foreach (var (disposition, echelle, avecMagasin) in essais)
        {
            var rangees = Rangees(disposition, avecMagasin ? magasin : null, article, prix, reglages.AfficherDetail);

            int Corps(Cellule cellule) => Math.Max(Points(CorpsMinimalMm), Points(cellule.Mm * echelle));
            int HauteurRangee(Rangee rangee) => rangee.Cellules.Max(c => HauteurLigne(Corps(c)));

            var corpsChiffres = Math.Max(Points(CorpsMinimalMm), Points(chiffresMm * echelle));
            var barres = hauteur - 2 * margeVerticale - rangees.Sum(HauteurRangee) - espace - HauteurLigne(corpsChiffres);
            var dernierEssai = (disposition, echelle, avecMagasin) == essais[^1];

            if (barres >= Points(BarresConfortablesMm) || (dernierEssai && barres >= Points(BarresMinimalesMm)))
            {
                return Disposer(rangees, Corps, HauteurRangee, corpsChiffres, barres);
            }
        }

        throw new EtiquetteImpossibleException(
            $"Une étiquette de {reglages.LargeurMm} × {reglages.HauteurMm} mm est trop petite pour porter " +
            "l'article et un code-barres lisible. Choisissez une étiquette plus haute, ou retirez-en le " +
            "prix ou le nom du magasin.");

        MiseEnPageEtiquette Disposer(
            List<Rangee> rangees,
            Func<Cellule, int> corpsDe,
            Func<Rangee, int> hauteurDe,
            int corpsChiffres,
            int barres)
        {
            var hauteurBarres = Math.Min(barres, Points(BarresMaximalesMm));
            var y = margeVerticale + (barres - hauteurBarres) / 2;
            var ecart = Math.Max(2, Points(1));

            var textes = new List<TexteEtiquette>();

            foreach (var rangee in rangees)
            {
                var hauteurRangee = hauteurDe(rangee);

                if (rangee.Cellules.Count == 1)
                {
                    var seule = rangee.Cellules[0];
                    textes.Add(new TexteEtiquette(seule.Texte, marge, y, interieur, corpsDe(seule), seule.Gras));
                }
                else
                {
                    // Taille et couleur à gauche, prix à droite, posés sur la
                    // même ligne de pied : le prix, plus gros, ne flotte pas.
                    var gauche = rangee.Cellules[0];
                    var droite = rangee.Cellules[1];
                    var largeurGauche = (int)(interieur * PartGauche) - ecart / 2;
                    var largeurDroite = interieur - largeurGauche - ecart;

                    textes.Add(new TexteEtiquette(
                        gauche.Texte, marge, y + hauteurRangee - HauteurLigne(corpsDe(gauche)),
                        largeurGauche, corpsDe(gauche), gauche.Gras, AlignementTexte.Gauche));

                    textes.Add(new TexteEtiquette(
                        droite.Texte, marge + interieur - largeurDroite, y + hauteurRangee - HauteurLigne(corpsDe(droite)),
                        largeurDroite, corpsDe(droite), droite.Gras, AlignementTexte.Droite));
                }

                y += hauteurRangee;
            }

            y += espace;

            // Le code est centré avec ses zones blanches, au point près.
            var debut = (largeur - (modules.Length + zoneGauche + zoneDroite) * module) / 2 + zoneGauche * module;
            var hautChiffres = y + hauteurBarres;

            var traits = new List<BarreEtiquette>();
            var m = 0;

            while (m < modules.Length)
            {
                if (!modules[m])
                {
                    m++;
                    continue;
                }

                var depart = m;

                while (m < modules.Length && modules[m])
                {
                    m++;
                }

                // Les barres de garde d'un EAN-13 descendent entre les
                // groupes de chiffres, comme sur tous les articles du commerce.
                var garde = format == FormatCodeBarres.Ean13 && EstGarde(depart);

                traits.Add(new BarreEtiquette(
                    debut + depart * module,
                    y,
                    (m - depart) * module,
                    hauteurBarres + (garde ? HauteurLigne(corpsChiffres) / 2 : 0)));
            }

            if (format == FormatCodeBarres.Ean13)
            {
                // Premier chiffre dans la zone blanche de gauche, puis deux
                // groupes de six sous chaque moitié du code.
                textes.Add(new TexteEtiquette(code[..1], debut - 6 * module - 9 * module / 2, hautChiffres, 9 * module, corpsChiffres, false));
                textes.Add(new TexteEtiquette(code[1..7], debut + 3 * module, hautChiffres, 42 * module, corpsChiffres, false));
                textes.Add(new TexteEtiquette(code[7..], debut + 50 * module, hautChiffres, 42 * module, corpsChiffres, false));
            }
            else
            {
                textes.Add(new TexteEtiquette(code, marge, hautChiffres, interieur, corpsChiffres, false));
            }

            return new MiseEnPageEtiquette(largeur, hauteur, format, module, textes, traits);
        }
    }

    /// <summary>Lignes de texte de l'étiquette, selon la disposition.</summary>
    private static List<Rangee> Rangees(
        Disposition disposition,
        string? magasin,
        ArticleEtiquette article,
        string? prix,
        bool afficherDetail)
    {
        var rangees = new List<Rangee>();
        var detail = !afficherDetail || string.IsNullOrWhiteSpace(article.Detail) ? null : article.Detail.Trim();

        if (magasin is not null)
        {
            rangees.Add(new Rangee([new Cellule(magasin, 1.6, true)]));
        }

        rangees.Add(new Rangee([new Cellule((article.Nom ?? string.Empty).Trim(), 2.1, true)]));

        if (disposition == Disposition.Etagee)
        {
            if (detail is not null)
            {
                rangees.Add(new Rangee([new Cellule(detail, 1.9, false)]));
            }

            if (prix is not null)
            {
                rangees.Add(new Rangee([new Cellule(prix, 2.8, true)]));
            }
        }
        else if (detail is not null && prix is not null)
        {
            rangees.Add(new Rangee([new Cellule(detail, 1.9, false), new Cellule(prix, 2.3, true)]));
        }
        else if ((detail ?? prix) is { } seul)
        {
            rangees.Add(new Rangee([new Cellule(seul, prix is null ? 1.9 : 2.3, prix is not null)]));
        }

        return rangees;
    }

    /// <summary>
    /// Étiquette de réglage : un cadre qui doit suivre exactement les bords
    /// de l'étiquette, et une règle graduée en millimètres le long du bord
    /// gauche, sur toute la hauteur du pas, espace compris.
    ///
    /// La règle donne directement la correction : le nombre lu au bord haut de
    /// l'étiquette (« ▲ 6 ») est le nombre d'appuis sur ▲ ou ▼. Sans elle, il
    /// fallait estimer à l'œil de combien le cadre descendait, et une photo ne
    /// le dit qu'à 2 mm près.
    /// </summary>
    /// <param name="reglages">Dimensions des étiquettes et décalages en cours.</param>
    /// <param name="numero">Rang de l'étiquette dans la série de réglage.</param>
    /// <param name="pointsParPouce">Résolution de l'imprimante.</param>
    public static MiseEnPageEtiquette Reglage(ReglagesEtiquettes reglages, int numero, int pointsParPouce = ResolutionCourante)
    {
        ArgumentNullException.ThrowIfNull(reglages);

        reglages = reglages.Normaliser();

        var parMm = pointsParPouce / 25.4;
        int Points(double mm) => (int)Math.Round(mm * parMm);

        var largeur = Points(reglages.LargeurMm);
        var hauteur = Points(reglages.HauteurMm);
        var pasMm = reglages.HauteurMm + reglages.EspaceMm;
        var pas = Points(pasMm);
        var trait = Math.Max(2, Points(0.3));

        // Le cadre, puis un repère au milieu des bords haut, bas et droit : on
        // voit d'un coup d'œil de quel côté il déborde. Le bord gauche porte
        // la règle.
        var barres = new List<BarreEtiquette>
        {
            new(0, 0, largeur, trait),
            new(0, hauteur - trait, largeur, trait),
            new(0, 0, trait, hauteur),
            new(largeur - trait, 0, trait, hauteur),
            new(largeur / 2 - trait / 2, 0, trait, Points(2)),
            new(largeur / 2 - trait / 2, hauteur - Points(2), trait, Points(2)),
            new(largeur - Points(2), hauteur / 2 - trait / 2, Points(2), trait)
        };
        var textes = new List<TexteEtiquette>();

        // La règle. Si l'étiquette commence k mm au-dessus du haut du pas, le
        // texte tombe k mm trop bas : « ▲k », graduation à k mm de la fin du
        // pas. S'il commence k mm plus bas, « ▼k », à k mm du haut. Les deux
        // moitiés se rejoignent au milieu du pas.
        //
        // Un nombre par millimètre, chacun juste sous son trait, sur deux
        // colonnes pour qu'ils ne se touchent pas : le premier nombre entier
        // sous le bord haut de l'étiquette est la correction, à moins d'un
        // millimètre près, sans rien interpoler. Le « ▲2 » lu à la place d'un
        // « ▲5 », entre deux nombres de deux en deux, ne recalait presque rien.
        var corpsRegle = Points(1.5);
        var moitie = (int)Math.Floor(pasMm / 2);
        var colonnes = new[] { Points(2.0), Points(5.6) };
        var derniers = new[] { int.MinValue / 2, int.MinValue / 2 };
        var dernier = int.MinValue / 2;

        void Graduer(int y, int valeur, string sens)
        {
            var colonne = valeur % 2;

            if (y < 0 || y + trait > pas
                      || y - derniers[colonne] < Points(1.9) || y - dernier < Points(0.9))
            {
                return;
            }

            derniers[colonne] = dernier = y;
            barres.Add(new BarreEtiquette(0, y, Points(1.6), trait));
            textes.Add(new TexteEtiquette(
                valeur == 0 ? "0" : $"{sens}{valeur}", colonnes[colonne], Math.Min(y, pas - corpsRegle),
                Points(3.6), corpsRegle, true, AlignementTexte.Gauche));
        }

        Graduer(0, 0, "");

        for (var k = 1; k <= moitie; k++)
        {
            Graduer(Points(k), k, "▼");
        }

        for (var k = (int)Math.Floor(pasMm) - moitie; k >= 1; k--)
        {
            Graduer(pas - Points(k), k, "▲");
        }

        // Les textes, à droite de la règle.
        var gauche = Points(10);
        var interieur = largeur - gauche - Points(2);
        var corpsTitre = Points(2.4);
        var corps = Points(1.8);
        var ligne = (int)Math.Ceiling(corps * Interligne);
        var ligneTitre = (int)Math.Ceiling(corpsTitre * Interligne);
        var hautTextes = (hauteur - ligneTitre - 3 * ligne) / 2;

        var decalages = string.Create(
            System.Globalization.CultureInfo.GetCultureInfo("fr-FR"),
            $"Côté {reglages.DecalageHorizontalEffectifMm:+0.#;-0.#;0} mm   Texte {reglages.DecalageContenuEffectifMm:+0.#;-0.#;0} mm");

        textes.Add(new TexteEtiquette($"RÉGLAGE {numero}", gauche, hautTextes, interieur, corpsTitre, true));
        textes.Add(new TexteEtiquette("1er nombre entier", gauche, hautTextes + ligneTitre, interieur, corps, false));
        textes.Add(new TexteEtiquette("en haut de la n° 2", gauche, hautTextes + ligneTitre + ligne, interieur, corps, false));
        textes.Add(new TexteEtiquette(decalages, gauche, hautTextes + ligneTitre + 2 * ligne, interieur, corps, false));

        return new MiseEnPageEtiquette(largeur, pas, FormatCodeBarres.Code128, 0, textes, barres);
    }

    /// <summary>
    /// Prix tel qu'on l'affiche sur un vêtement : « 2 500 DA », sans les
    /// centimes quand il n'y en a pas.
    /// </summary>
    public static string FormaterPrix(decimal prix, string? symboleDevise)
    {
        var format = prix == decimal.Truncate(prix) ? "#,0" : "#,0.00";

        return $"{prix.ToString(format, FormatageMontant.CultureApplication)} " +
               $"{(string.IsNullOrWhiteSpace(symboleDevise) ? FormatageMontant.SymboleParDefaut : symboleDevise)}";
    }

    /// <summary>Taille et couleur, dans l'ordre où on les cherche sur une étiquette.</summary>
    public static string Detail(string? taille, string? couleur) =>
        string.Join(" — ", new[] { string.IsNullOrWhiteSpace(taille) ? null : $"Taille {taille.Trim()}", couleur?.Trim() }
            .Where(p => !string.IsNullOrWhiteSpace(p)));

    /// <summary>Barres de garde d'un EAN-13 : début, milieu et fin.</summary>
    private static bool EstGarde(int module) => module is 0 or 2 or 46 or 48 or 92 or 94;

    private static (FormatCodeBarres Format, bool[] Modules) Motif(string code)
    {
        if (code.Length == 0)
        {
            throw new EtiquetteImpossibleException(
                "Cet article n'a pas de code-barres. Ouvrez la déclinaison et enregistrez-la : le " +
                "logiciel lui en attribue un.");
        }

        if (CodesBarres.EstEan13(code))
        {
            return (FormatCodeBarres.Ean13, new EAN13Writer().encode(code));
        }

        try
        {
            return (FormatCodeBarres.Code128, new Code128Writer().encode(code));
        }
        catch (ArgumentException)
        {
            throw new EtiquetteImpossibleException(
                $"Le code-barres « {code} » contient des caractères qu'un code-barres ne peut pas porter " +
                "(accents, symboles). Corrigez-le dans la déclinaison, ou videz-le pour que le logiciel en " +
                "attribue un.");
        }
    }
}

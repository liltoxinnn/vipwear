using System.Globalization;
using System.Text;

namespace GestionMagasin.Application.Impression;

/// <summary>
/// Étiquettes en commandes TSPL, le langage des imprimantes d'étiquettes,
/// que comprennent aussi les imprimantes « tickets et étiquettes » comme la
/// 617-R58P.
///
/// Contrairement à une imprimante de tickets, l'imprimante voit l'espace
/// entre deux étiquettes : chacune est calée par l'imprimante elle-même, et
/// rien ne glisse d'une étiquette ni d'une série à l'autre, quel que soit
/// l'endroit où le papier s'était arrêté.
///
/// La page couvre toute la tête, comme un ticket : l'étiquette y est centrée,
/// et ◀ ▶ la déplacent comme sur l'imprimante de tickets. Chaque article est
/// dessiné une fois et imprimé autant de fois que demandé.
/// </summary>
public static class Tspl
{
    private static readonly Encoding Ascii = Encoding.Latin1;

    /// <summary>
    /// Travail complet : format, puis, pour chaque article, son image et le
    /// nombre d'exemplaires.
    /// </summary>
    public static byte[] Etiquettes(IReadOnlyList<ImageEtiquette> etiquettes, ReglagesEtiquettes reglages)
    {
        ArgumentNullException.ThrowIfNull(etiquettes);
        ArgumentNullException.ThrowIfNull(reglages);

        reglages = reglages.Normaliser();

        var largeur = Largeur(reglages);
        var hauteur = BandeEtiquettes.Points(reglages.HauteurMm);

        using var flux = new MemoryStream();

        Ecrire(flux, Entete(reglages));

        foreach (var etiquette in etiquettes.Where(e => e.Nombre > 0))
        {
            Ecrire(flux, "CLS\r\n");
            Ecrire(flux, Invariant($"BITMAP 0,0,{(largeur + 7) / 8},{hauteur},0,"));
            flux.Write(Bits(Placer(etiquette, largeur, hauteur, reglages), largeur, hauteur));
            Ecrire(flux, "\r\n");
            Ecrire(flux, Invariant($"PRINT 1,{etiquette.Nombre}\r\n"));
        }

        return flux.ToArray();
    }

    /// <summary>
    /// Essai sans image : l'imprimante mesure ses étiquettes, puis en imprime
    /// deux, encadrées au bord. Une imprimante qui ne comprend pas le TSPL
    /// imprime à la place quelques lignes de texte (« SIZE 48 mm… ») : rien
    /// d'autre, ni image ni caractères au hasard.
    /// </summary>
    public static byte[] Essai(ReglagesEtiquettes reglages)
    {
        ArgumentNullException.ThrowIfNull(reglages);

        reglages = reglages.Normaliser();

        var largeur = Largeur(reglages);
        var largeurEtiquette = BandeEtiquettes.Points(reglages.LargeurMm);
        var hauteur = BandeEtiquettes.Points(reglages.HauteurMm);
        var gauche = Math.Max(0, (largeur - largeurEtiquette) / 2 + BandeEtiquettes.Points(reglages.DecalageHorizontalEffectifMm));
        var droite = Math.Min(largeur - 1, gauche + largeurEtiquette - 1);

        var texte = new StringBuilder(Entete(reglages));
        texte.Append("GAPDETECT\r\n");

        for (var numero = 1; numero <= 2; numero++)
        {
            texte.Append("CLS\r\n");
            texte.Append(Invariant($"BOX {gauche},0,{droite},{hauteur - 1},3\r\n"));
            texte.Append(Invariant($"TEXT {gauche + 16},{hauteur / 10},\"3\",0,1,1,\"ESSAI {numero}\"\r\n"));
            texte.Append(Invariant($"TEXT {gauche + 16},{hauteur * 2 / 5},\"2\",0,1,1,\"LE CADRE SUIT\"\r\n"));
            texte.Append(Invariant($"TEXT {gauche + 16},{hauteur * 3 / 5},\"2\",0,1,1,\"LES BORDS ?\"\r\n"));
            texte.Append("PRINT 1,1\r\n");
        }

        return Ascii.GetBytes(texte.ToString());
    }

    /// <summary>Largeur de la page : toute la tête de l'imprimante de 58 mm.</summary>
    public static int Largeur(ReglagesEtiquettes reglages) =>
        BandeEtiquettes.PointsParLigne(reglages.TypeEffectif);

    /// <summary>
    /// Format de l'étiquette et de l'espace qui la sépare de la suivante,
    /// sens d'impression, origine, et arrêt à la barre de découpe.
    /// </summary>
    private static string Entete(ReglagesEtiquettes reglages) =>
        Invariant($"SIZE {Millimetres(Largeur(reglages) / 8.0)} mm,{Millimetres(reglages.HauteurMm)} mm\r\n") +
        Invariant($"GAP {Millimetres(reglages.EspaceMm)} mm,0 mm\r\n") +
        "DIRECTION 1\r\n" +
        "REFERENCE 0,0\r\n" +
        "SET TEAR ON\r\n";

    /// <summary>
    /// L'étiquette sur la page : centrée sur la tête, décalée de côté par
    /// ◀ ▶, montée ou descendue par ▲ ▼. Ce qui dépasse est coupé.
    /// </summary>
    private static byte[] Placer(ImageEtiquette etiquette, int largeur, int hauteur, ReglagesEtiquettes reglages)
    {
        var page = new byte[largeur * hauteur];
        Array.Fill(page, (byte)255);

        var gauche = (largeur - etiquette.Largeur) / 2 + BandeEtiquettes.Points(reglages.DecalageHorizontalEffectifMm);
        var haut = -BandeEtiquettes.Points(reglages.DecalageModeEtiquettesMm);

        for (var y = 0; y < etiquette.Hauteur; y++)
        {
            var rangee = haut + y;

            if (rangee < 0 || rangee >= hauteur)
            {
                continue;
            }

            for (var x = 0; x < etiquette.Largeur; x++)
            {
                var colonne = gauche + x;

                if (colonne >= 0 && colonne < largeur)
                {
                    page[rangee * largeur + colonne] = etiquette.Gris[y * etiquette.Largeur + x];
                }
            }
        }

        return page;
    }

    /// <summary>
    /// Image TSPL : un bit par point, le premier à gauche dans le bit de
    /// poids fort ; en TSPL, un bit à 1 laisse le point blanc, un bit à 0
    /// l'imprime en noir — l'inverse des images ESC/POS.
    /// </summary>
    public static byte[] Bits(byte[] gris, int largeur, int hauteur)
    {
        ArgumentNullException.ThrowIfNull(gris);

        var octetsParLigne = (largeur + 7) / 8;
        var bits = new byte[octetsParLigne * hauteur];
        Array.Fill(bits, (byte)0xFF);

        for (var y = 0; y < hauteur; y++)
        {
            for (var x = 0; x < largeur; x++)
            {
                if (gris[y * largeur + x] < 128)
                {
                    bits[y * octetsParLigne + x / 8] &= (byte)~(0x80 >> (x % 8));
                }
            }
        }

        return bits;
    }

    private static string Millimetres(double mm) => mm.ToString("0.#", CultureInfo.InvariantCulture);

    private static string Invariant(FormattableString texte) => texte.ToString(CultureInfo.InvariantCulture);

    private static void Ecrire(Stream flux, string texte) => flux.Write(Ascii.GetBytes(texte));
}

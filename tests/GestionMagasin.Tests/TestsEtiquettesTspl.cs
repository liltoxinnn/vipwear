using System.Text;
using GestionMagasin.Application.Impression;
using Xunit;

namespace GestionMagasin.Tests;

/// <summary>
/// Mode étiquettes d'une imprimante « tickets et étiquettes » (617-R58P) :
/// commandes TSPL, chaque étiquette calée par l'imprimante sur l'espace qui
/// la précède.
/// </summary>
public class TestsEtiquettesTspl
{
    private static readonly ReglagesEtiquettes ModeEtiquettes = new()
    {
        NomImprimante = "POS-58 R58P",
        Type = TypeImprimanteEtiquettes.ModeEtiquettes58,
        LargeurMm = 40,
        HauteurMm = 20,
        EspaceMm = 3
    };

    /// <summary>Octets d'une rangée de la page : toute la tête de 384 points.</summary>
    private const int OctetsParRangee = 48;

    private const int Rangees = 160;

    private static ImageEtiquette Noire(int nombre) =>
        new(Enumerable.Repeat((byte)0, 320 * 160).ToArray(), 320, 160, nombre);

    private static string Texte(byte[] travail) => Encoding.Latin1.GetString(travail);

    /// <summary>Position de l'image du n-ième BITMAP dans le travail.</summary>
    private static int DebutImage(byte[] travail, int rang = 0)
    {
        var texte = Texte(travail);
        var position = -1;

        for (var i = 0; i <= rang; i++)
        {
            position = texte.IndexOf("BITMAP ", position + 1, StringComparison.Ordinal);
        }

        // « BITMAP x,y,largeur,hauteur,mode, » : l'image suit la cinquième virgule.
        for (var virgule = 0; virgule < 5; virgule++)
        {
            position = texte.IndexOf(',', position + 1);
        }

        return position + 1;
    }

    private static byte[] Image(byte[] travail, int rang = 0) =>
        travail.AsSpan(DebutImage(travail, rang), OctetsParRangee * Rangees).ToArray();

    [Fact]
    public void Le_mode_etiquettes_part_directement_sans_regle_ni_recalage()
    {
        Assert.True(ModeEtiquettes.EnModeEtiquettes);
        Assert.True(ModeEtiquettes.EnvoiDirect);
        Assert.False(ModeEtiquettes.SurImprimanteDeTickets);

        var tickets = ModeEtiquettes with { Type = TypeImprimanteEtiquettes.Tickets58 };
        Assert.False(tickets.EnModeEtiquettes);
        Assert.True(tickets.EnvoiDirect);

        var etiquettes = ModeEtiquettes with { Type = TypeImprimanteEtiquettes.Etiquettes };
        Assert.False(etiquettes.EnvoiDirect);

        // Jamais deviné : il s'essaie d'abord.
        Assert.Equal(TypeImprimanteEtiquettes.Tickets58, ReglagesEtiquettes.Deviner("POS-58 R58P"));
    }

    [Fact]
    public void Le_travail_annonce_l_etiquette_et_son_espace_puis_chaque_article()
    {
        var travail = Tspl.Etiquettes([Noire(3), Noire(0), Noire(2)], ModeEtiquettes);
        var texte = Texte(travail);

        Assert.StartsWith(
            "SIZE 48 mm,20 mm\r\nGAP 3 mm,0 mm\r\nDIRECTION 1\r\nREFERENCE 0,0\r\nSET TEAR ON\r\nCLS\r\nBITMAP 0,0,48,160,0,",
            texte);

        // Un article à zéro n'est pas envoyé ; les autres, dessinés une fois,
        // sont imprimés autant de fois que demandé.
        Assert.Equal(2, texte.Split("BITMAP ").Length - 1);
        Assert.Contains("\r\nPRINT 1,3\r\nCLS\r\n", texte);
        Assert.EndsWith("\r\nPRINT 1,2\r\n", texte);

        var entete = Encoding.Latin1.GetByteCount(
            "SIZE 48 mm,20 mm\r\nGAP 3 mm,0 mm\r\nDIRECTION 1\r\nREFERENCE 0,0\r\nSET TEAR ON\r\n");
        var bloc = Encoding.Latin1.GetByteCount("CLS\r\nBITMAP 0,0,48,160,0,") + OctetsParRangee * Rangees + 2;
        Assert.Equal(entete + bloc + "PRINT 1,3\r\n".Length + bloc + "PRINT 1,2\r\n".Length, travail.Length);

        // Espace au dixième, en notation à point quelle que soit la langue du poste.
        Assert.StartsWith(
            "SIZE 48 mm,20 mm\r\nGAP 3.2 mm,0 mm\r\n",
            Texte(Tspl.Etiquettes([Noire(1)], ModeEtiquettes with { EspaceMm = 3.2 })));
    }

    [Fact]
    public void Un_bit_a_zero_imprime_le_point_l_etiquette_est_centree_sur_la_tete()
    {
        var image = Image(Tspl.Etiquettes([Noire(1)], ModeEtiquettes));

        // 320 points noirs au milieu des 384 de la tête : 4 octets blancs de
        // chaque côté, 40 noirs au milieu, sur chaque rangée.
        for (var rangee = 0; rangee < Rangees; rangee++)
        {
            var octets = image.AsSpan(rangee * OctetsParRangee, OctetsParRangee);

            Assert.True(octets[..4].ToArray().All(o => o == 0xFF));
            Assert.True(octets[4..44].ToArray().All(o => o == 0x00));
            Assert.True(octets[44..].ToArray().All(o => o == 0xFF));
        }
    }

    [Fact]
    public void Gauche_droite_et_haut_bas_deplacent_l_image_sur_la_page()
    {
        // 4 mm à gauche : l'étiquette part du bord de la tête.
        var aGauche = Image(Tspl.Etiquettes([Noire(1)], ModeEtiquettes with { DecalageHorizontalMm = -4 }));
        Assert.True(aGauche.AsSpan(0, 40).ToArray().All(o => o == 0x00));
        Assert.True(aGauche.AsSpan(40, 8).ToArray().All(o => o == 0xFF));

        // Monté de 1 mm : les 8 dernières rangées restent blanches.
        var monte = Image(Tspl.Etiquettes([Noire(1)], ModeEtiquettes with { DecalageModeEtiquettesMm = 1 }));
        Assert.Equal(0x00, monte[(Rangees - 9) * OctetsParRangee + 10]);
        Assert.True(monte.AsSpan((Rangees - 8) * OctetsParRangee).ToArray().All(o => o == 0xFF));

        // Descendu de 1 mm : les 8 premières.
        var descendu = Image(Tspl.Etiquettes([Noire(1)], ModeEtiquettes with { DecalageModeEtiquettesMm = -1 }));
        Assert.True(descendu.AsSpan(0, 8 * OctetsParRangee).ToArray().All(o => o == 0xFF));
        Assert.Equal(0x00, descendu[8 * OctetsParRangee + 10]);
    }

    [Fact]
    public void L_essai_ne_contient_que_du_texte_lisible_et_fait_mesurer_les_etiquettes()
    {
        var essai = Tspl.Essai(ModeEtiquettes with { Type = TypeImprimanteEtiquettes.Tickets58 });
        var texte = Texte(essai);

        // Une imprimante qui ne comprend pas le TSPL imprime ces lignes telles
        // quelles : pas un octet de commande ni d'image.
        Assert.All(essai, o => Assert.True(o is >= 0x20 and < 0x7F or (byte)'\r' or (byte)'\n'));

        Assert.StartsWith("SIZE 48 mm,20 mm\r\nGAP 3 mm,0 mm\r\n", texte);
        Assert.Contains("\r\nGAPDETECT\r\n", texte);
        Assert.Equal(2, texte.Split("PRINT 1,1\r\n").Length - 1);
        Assert.Contains("\r\nBOX 32,0,351,159,3\r\n", texte);
        Assert.Contains("\"ESSAI 2\"", texte);
    }

    [Fact]
    public void Le_reglage_du_mode_etiquettes_est_un_cadre_seul_a_la_taille_de_l_etiquette()
    {
        var reglage = CompositionEtiquette.Reglage(ModeEtiquettes with { DecalageModeEtiquettesMm = -2 }, 1, BandeEtiquettes.Resolution);

        Assert.Equal(160, reglage.Hauteur);
        Assert.Contains(reglage.Textes, t => t.Texte == "Le cadre suit");
        Assert.Contains(reglage.Textes, t => t.Texte == "Côté 0 mm   Texte -2 mm");
        Assert.DoesNotContain(reglage.Textes, t => t.Texte.StartsWith('▲') || t.Texte.StartsWith('▼'));
        Assert.All(reglage.Barres, b => Assert.InRange(b.Y, 0, 160 - b.Hauteur));
    }

    [Fact]
    public void Le_mode_et_son_reglage_fin_sont_retenus_et_bornes()
    {
        var relus = ReglagesEtiquettes.DepuisJson((ModeEtiquettes with { DecalageModeEtiquettesMm = 1.5 }).VersJson());

        Assert.Equal(TypeImprimanteEtiquettes.ModeEtiquettes58, relus.Type);
        Assert.Equal(1.5, relus.DecalageModeEtiquettesMm);
        Assert.Equal(5, (ModeEtiquettes with { DecalageModeEtiquettesMm = 9 }).Normaliser().DecalageModeEtiquettesMm);

        // Le texte remonté d'office des versions 5 et 6 ne concerne que
        // l'imprimante de tickets.
        var anciens = ReglagesEtiquettes.DepuisJson(
            """{ "Version": 6, "NomImprimante": "POS-58 R58P", "Type": "ModeEtiquettes58", "LargeurMm": 40, "HauteurMm": 20 }""");
        Assert.Equal(0, anciens.DecalageModeEtiquettesMm);
        Assert.Equal(0, anciens.DecalageContenuEffectifMm);
    }
}

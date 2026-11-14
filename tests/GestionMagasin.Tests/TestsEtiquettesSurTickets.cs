using GestionMagasin.Application.Impression;
using GestionMagasin.Domain.Common;
using Xunit;
using ZXing;
using ZXing.Common;

namespace GestionMagasin.Tests;

/// <summary>
/// Étiquettes sur une imprimante de tickets (POS-58 R58P) garnie d'un
/// rouleau d'étiquettes de 40 × 20 mm, espacées de 3 mm.
///
/// Elle ne voit pas les étiquettes : la série part en une seule image, chaque
/// étiquette exactement un pas plus bas que la précédente, toutes
/// identiques. Monter ou descendre le texte recale le papier une seule fois.
/// </summary>
public class TestsEtiquettesSurTickets
{
    /// <summary>Pas des étiquettes du magasin : 20 mm plus 3 mm d'espace, à 8 points par millimètre.</summary>
    private const int PasMagasin = 184;

    /// <summary>Réglages neutres : ni décalage latéral, ni texte déplacé, ni recalage en attente.</summary>
    private static readonly ReglagesEtiquettes R58P = new()
    {
        NomImprimante = "POS-58 R58P",
        LargeurMm = 40,
        HauteurMm = 20,
        EspaceMm = 3,
        DecalageHorizontalMm = 0,
        DecalageContenuMm = 0,
        DecalageContenuAppliqueMm = 0
    };

    /// <summary>Étiquette toute noire, pour repérer exactement où elle tombe.</summary>
    private static ImageEtiquette Noire(int nombre) =>
        new(Enumerable.Repeat((byte)0, 320 * 160).ToArray(), 320, 160, nombre);

    /// <summary>Barres d'une étiquette composée, en niveaux de gris (le texte ne se dessine que sous Windows).</summary>
    private static ImageEtiquette Barres(MiseEnPageEtiquette mise, int nombre)
    {
        var image = new byte[mise.Largeur * mise.Hauteur];
        Array.Fill(image, (byte)255);

        foreach (var barre in mise.Barres)
        {
            for (var y = barre.Y; y < barre.Y + barre.Hauteur; y++)
            {
                for (var x = barre.X; x < barre.X + barre.Largeur; x++)
                {
                    image[y * mise.Largeur + x] = 0;
                }
            }
        }

        return new ImageEtiquette(image, mise.Largeur, mise.Hauteur, nombre);
    }

    // ------------------------------------------------------------------
    // Sorte d'imprimante et pas
    // ------------------------------------------------------------------

    [Theory]
    [InlineData("POS-58 R58P", TypeImprimanteEtiquettes.Tickets58)]
    [InlineData("POS58 Printer", TypeImprimanteEtiquettes.Tickets58)]
    [InlineData("XP-80C", TypeImprimanteEtiquettes.Tickets80)]
    [InlineData("Xprinter XP-365B", TypeImprimanteEtiquettes.Etiquettes)]
    [InlineData("ZDesigner GK420d", TypeImprimanteEtiquettes.Etiquettes)]
    [InlineData("Microsoft Print to PDF", TypeImprimanteEtiquettes.Etiquettes)]
    public void La_sorte_d_imprimante_se_devine_a_son_nom(string nom, TypeImprimanteEtiquettes attendu)
    {
        Assert.Equal(attendu, ReglagesEtiquettes.Deviner(nom));
        Assert.Equal(attendu, new ReglagesEtiquettes { NomImprimante = nom }.TypeEffectif);
    }

    [Fact]
    public void La_sorte_choisie_a_la_main_l_emporte_sur_le_nom()
    {
        Assert.False((R58P with { Type = TypeImprimanteEtiquettes.Etiquettes }).SurImprimanteDeTickets);
    }

    [Fact]
    public void Les_rouleaux_du_magasin_ont_3_mm_d_espace_soit_un_pas_de_23_mm()
    {
        Assert.Equal(3, new ReglagesEtiquettes().EspaceMm);
        Assert.Equal(PasMagasin, BandeEtiquettes.Pas(R58P));
        Assert.Equal(180, BandeEtiquettes.Pas(R58P with { EspaceMm = 2.5 }));
    }

    [Fact]
    public void L_ancien_espace_de_2_mm_retenu_devient_3_mm()
    {
        var anciens = ReglagesEtiquettes.DepuisJson(
            """{ "Version": 4, "NomImprimante": "POS-58 R58P", "LargeurMm": 40, "HauteurMm": 20, "EspaceMm": 2 }""");

        Assert.Equal(3, anciens.EspaceMm);

        // Réglé depuis, même à 2 mm, il est gardé.
        Assert.Equal(2, ReglagesEtiquettes.DepuisJson((R58P with { EspaceMm = 2 }).VersJson()).EspaceMm);
    }

    // ------------------------------------------------------------------
    // La bande
    // ------------------------------------------------------------------

    [Fact]
    public void Chaque_etiquette_tombe_exactement_un_pas_plus_bas()
    {
        var (gris, largeur, hauteur) = BandeEtiquettes.Assembler([Noire(2), Noire(1)], R58P);

        Assert.Equal(384, largeur);

        // Trois étiquettes, plus le pas qui fait sortir la dernière.
        Assert.Equal(4 * PasMagasin, hauteur);

        var gauche = (384 - 320) / 2;

        for (var i = 0; i < 3; i++)
        {
            var haut = i * PasMagasin;

            if (haut > 0)
            {
                Assert.Equal(255, gris[(haut - 1) * largeur + gauche]);
            }

            Assert.Equal(0, gris[haut * largeur + gauche]);
            Assert.Equal(0, gris[(haut + 159) * largeur + gauche + 319]);
            Assert.Equal(255, gris[(haut + 160) * largeur + gauche]);
            Assert.Equal(255, gris[haut * largeur + gauche - 1]);
            Assert.Equal(255, gris[haut * largeur + gauche + 320]);
        }
    }

    [Fact]
    public void Toutes_les_etiquettes_d_une_serie_sont_identiques()
    {
        // Le texte qui grandissait d'une étiquette à l'autre : la première était
        // composée plus serrée que les suivantes. Elles sont désormais toutes
        // pareilles, au point près — même avec le texte monté.
        var reglages = R58P with { DecalageContenuMm = 3, DecalageContenuAppliqueMm = 0 };
        var mise = CompositionEtiquette.Composer(
            new ArticleEtiquette("bas survette g taille", "", 2_900m, CodesBarres.ComposerCodeMagasin(1227)),
            "VIP MEN’S STORE", "DA", reglages, BandeEtiquettes.Resolution);

        var (gris, largeur, _) = BandeEtiquettes.Assembler([Barres(mise, 3)], reglages);
        var debut = BandeEtiquettes.AvanceDeRecalage(reglages);

        for (var i = 1; i < 3; i++)
        {
            for (var rangee = 0; rangee < 160; rangee++)
            {
                var premiere = gris.AsSpan((debut + rangee) * largeur, largeur);
                var autre = gris.AsSpan((debut + i * PasMagasin + rangee) * largeur, largeur);

                Assert.True(premiere.SequenceEqual(autre), $"Étiquette {i + 1}, rangée {rangee} différente de la première.");
            }
        }
    }

    [Fact]
    public void Sans_changement_du_texte_la_serie_commence_sans_aucun_blanc()
    {
        var reglages = R58P with { DecalageContenuMm = 3, DecalageContenuAppliqueMm = 3 };

        var (gris, largeur, hauteur) = BandeEtiquettes.Assembler([Noire(1)], reglages);

        Assert.Equal(0, BandeEtiquettes.AvanceDeRecalage(reglages));
        Assert.Equal(0, gris[0 * largeur + (384 - 320) / 2]);
        Assert.Equal(2 * PasMagasin, hauteur);
    }

    [Theory]
    [InlineData(3, 0, PasMagasin - 24)]
    [InlineData(5, 3, PasMagasin - 16)]
    [InlineData(-2, 0, 16)]
    [InlineData(0, 3, 24)]
    [InlineData(3, 3, 0)]
    public void Monter_ou_descendre_le_texte_recale_le_papier_une_seule_fois(double voulu, double applique, int avance)
    {
        // Monter de 3 mm : reculer est impossible, le papier avance d'un pas
        // moins 3 mm et l'étiquette suivante arrive à la bonne place.
        var reglages = R58P with { DecalageContenuMm = voulu, DecalageContenuAppliqueMm = applique };

        Assert.Equal(avance, BandeEtiquettes.AvanceDeRecalage(reglages));

        var (gris, largeur, hauteur) = BandeEtiquettes.Assembler([Noire(2)], reglages);
        var gauche = (384 - 320) / 2;

        // Le recalage, puis les étiquettes au pas exact, puis le pas de sortie.
        Assert.Equal(avance + 3 * PasMagasin, hauteur);

        if (avance > 0)
        {
            Assert.Equal(255, gris[(avance - 1) * largeur + gauche]);
        }

        Assert.Equal(0, gris[avance * largeur + gauche]);
        Assert.Equal(0, gris[(avance + PasMagasin) * largeur + gauche]);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(3, 0)]
    [InlineData(-4, 2)]
    [InlineData(10, -10)]
    public void Apres_le_recalage_le_travail_avance_d_un_nombre_entier_de_pas(double voulu, double applique)
    {
        var reglages = R58P with { DecalageContenuMm = voulu, DecalageContenuAppliqueMm = applique };

        var (_, _, hauteur) = BandeEtiquettes.Assembler([Noire(3)], reglages);

        Assert.Equal(0, (hauteur - BandeEtiquettes.AvanceDeRecalage(reglages)) % PasMagasin);
    }

    [Fact]
    public void Le_decalage_horizontal_deplace_l_impression_et_coupe_ce_qui_depasse()
    {
        var (gris, largeur, _) = BandeEtiquettes.Assembler([Noire(1)], R58P with { DecalageHorizontalMm = 3 });
        var gauche = (384 - 320) / 2 + 24;

        Assert.Equal(255, gris[0 * largeur + gauche - 1]);
        Assert.Equal(0, gris[0 * largeur + gauche]);

        // Poussée de 20 mm, l'étiquette sort de la tête : le bord est perdu,
        // sans erreur ni débordement sur la rangée suivante.
        var (coupee, _, _) = BandeEtiquettes.Assembler([Noire(1)], R58P with { DecalageHorizontalMm = 20 });

        Assert.Equal(0, coupee[0 * largeur + 383]);
        Assert.Equal(255, coupee[1 * largeur + 0]);
    }

    [Fact]
    public void Sur_une_imprimante_de_58_l_etiquette_part_5_mm_a_gauche_d_office()
    {
        // Le rouleau de 40 mm se cale contre la paroi de gauche du logement :
        // au milieu de la tête, l'étiquette sortait 5 à 6 mm trop à droite.
        var reglages = new ReglagesEtiquettes { NomImprimante = "POS-58 R58P" };

        Assert.Null(reglages.DecalageHorizontalMm);
        Assert.Equal(-5, reglages.DecalageHorizontalEffectifMm);

        var (gris, largeur, _) = BandeEtiquettes.Assembler([Noire(1)], reglages);
        var haut = BandeEtiquettes.AvanceDeRecalage(reglages);
        var gauche = (384 - 320) / 2 - 40;

        // Les 8 premières colonnes de l'étiquette — sa marge — tombent hors de
        // la tête ; le reste commence au tout premier point.
        Assert.Equal(-8, gauche);
        Assert.Equal(0, gris[haut * largeur + 0]);
        Assert.Equal(0, gris[haut * largeur + 320 + gauche - 1]);
        Assert.Equal(255, gris[haut * largeur + 320 + gauche]);

        // Une imprimante d'étiquettes, elle, n'a aucun décalage d'office.
        Assert.Equal(0, new ReglagesEtiquettes { NomImprimante = "Xprinter XP-365B" }.DecalageHorizontalEffectifMm);
    }

    [Fact]
    public void Le_code_barres_se_relit_dans_la_bande_envoyee_a_l_imprimante()
    {
        var code = CodesBarres.ComposerCodeMagasin(1227);
        var mise = CompositionEtiquette.Composer(
            new ArticleEtiquette("bas survette g taille", "", 2_900m, code), "VIP MEN’S STORE", "DA", R58P);

        var (gris, largeur, hauteur) = BandeEtiquettes.Assembler([Barres(mise, 2)], R58P);

        // L'image passe par la même conversion que pour les tickets.
        var points = Monochrome.VersPoints(gris, largeur, hauteur);
        var pas = Monochrome.OctetsParRangee(largeur);
        var relu = new byte[largeur * hauteur];

        for (var y = 0; y < hauteur; y++)
        {
            for (var x = 0; x < largeur; x++)
            {
                relu[y * largeur + x] = (points[y * pas + x / 8] & (0x80 >> (x % 8))) != 0 ? (byte)0 : (byte)255;
            }
        }

        var lecteur = new BarcodeReaderGeneric
        {
            Options = new DecodingOptions { PossibleFormats = [BarcodeFormat.EAN_13], TryHarder = true }
        };

        Assert.Equal(code, lecteur.Decode(new RGBLuminanceSource(
            relu, largeur, hauteur, RGBLuminanceSource.BitmapFormat.Gray8))?.Text);
    }

    [Fact]
    public void La_serie_part_en_image_seule_sans_coupe_ni_avance_en_lignes()
    {
        var (gris, largeur, hauteur) = BandeEtiquettes.Assembler([Noire(1)], R58P);
        var points = Monochrome.VersPoints(gris, largeur, hauteur);

        var travail = EscPos.Etiquettes(points, largeur, hauteur);

        Assert.Equal([0x1B, 0x40], travail[..2]);

        // Un en-tête d'image par bande de 128 rangées, et rien d'autre.
        var bandes = (hauteur + EscPos.RangeesParBande - 1) / EscPos.RangeesParBande;
        Assert.Equal(2 + bandes * 8 + points.Length, travail.Length);
    }

    [Fact]
    public void L_etiquette_de_reglage_dessine_un_cadre_aux_bords_exacts()
    {
        var reglage = CompositionEtiquette.Reglage(R58P, 3, BandeEtiquettes.Resolution);

        Assert.Equal(320, reglage.Largeur);
        Assert.Equal(160, reglage.Hauteur);
        Assert.Contains(reglage.Barres, b => b is { X: 0, Y: 0, Largeur: 320 });
        Assert.Contains(reglage.Barres, b => b.X == 0 && b.Y + b.Hauteur == 160 && b.Largeur == 320);
        Assert.Contains(reglage.Barres, b => b is { X: 0, Y: 0, Hauteur: 160 });
        Assert.Contains(reglage.Barres, b => b.X + b.Largeur == 320 && b.Hauteur == 160);
        Assert.Contains(reglage.Textes, t => t.Texte == "RÉGLAGE 3");
        Assert.All(reglage.Barres, b =>
        {
            Assert.InRange(b.X, 0, 320 - b.Largeur);
            Assert.InRange(b.Y, 0, 160 - b.Hauteur);
        });
    }

    // ------------------------------------------------------------------
    // Réglages retenus
    // ------------------------------------------------------------------

    [Fact]
    public void Sur_une_imprimante_de_tickets_le_texte_monte_de_3_mm_d_office()
    {
        Assert.Equal(3, new ReglagesEtiquettes { NomImprimante = "POS-58 R58P" }.DecalageContenuEffectifMm);
        Assert.Equal(0, new ReglagesEtiquettes { NomImprimante = "Xprinter XP-365B" }.DecalageContenuEffectifMm);
    }

    [Fact]
    public void Un_decalage_lateral_reste_a_zero_des_versions_precedentes_prend_celui_d_office()
    {
        var anciens = ReglagesEtiquettes.DepuisJson(
            """{ "Version": 3, "NomImprimante": "POS-58 R58P", "LargeurMm": 40, "HauteurMm": 20, "DecalageHorizontalMm": 0, "DecalageVerticalMm": 6 }""");

        Assert.Equal(-5, anciens.DecalageHorizontalEffectifMm);

        // Réglé depuis, même à zéro, il est gardé.
        var regle = new ReglagesEtiquettes { NomImprimante = "POS-58 R58P", DecalageHorizontalMm = 0 };
        Assert.Equal(0, ReglagesEtiquettes.DepuisJson(regle.VersJson()).DecalageHorizontalEffectifMm);
    }

    [Fact]
    public void Le_deplacement_du_texte_et_celui_deja_obtenu_sont_retenus_et_bornes()
    {
        var regle = R58P with { DecalageContenuMm = 4, DecalageContenuAppliqueMm = 3 };
        var relus = ReglagesEtiquettes.DepuisJson(regle.VersJson());

        Assert.Equal(4, relus.DecalageContenuEffectifMm);
        Assert.Equal(3, relus.DecalageContenuAppliqueMm);
        Assert.Equal(10, (R58P with { DecalageContenuMm = 25 }).Normaliser().DecalageContenuMm);
        Assert.Equal(-10, (R58P with { DecalageContenuAppliqueMm = -40 }).Normaliser().DecalageContenuAppliqueMm);
    }

    [Fact]
    public void Les_reglages_de_position_sont_retenus_et_bornes()
    {
        var reglages = R58P with
        {
            Type = TypeImprimanteEtiquettes.Tickets58,
            EspaceMm = 2.46,
            DecalageHorizontalMm = -3.5,
            AfficherDetail = true
        };

        var relus = ReglagesEtiquettes.DepuisJson(reglages.VersJson());

        Assert.Equal(TypeImprimanteEtiquettes.Tickets58, relus.Type);
        Assert.Equal(2.5, relus.EspaceMm);
        Assert.Equal(-3.5, relus.DecalageHorizontalMm);
        Assert.True(relus.AfficherDetail);

        // Un fichier d'avant ces réglages prend les valeurs d'origine.
        var anciens = ReglagesEtiquettes.DepuisJson("""{ "NomImprimante": "POS-58 R58P", "LargeurMm": 40, "HauteurMm": 20 }""");

        Assert.Null(anciens.Type);
        Assert.Equal(TypeImprimanteEtiquettes.Tickets58, anciens.TypeEffectif);
        Assert.Equal(ReglagesEtiquettes.EspaceParDefaut, anciens.EspaceMm);
        Assert.False(anciens.AfficherDetail);
    }
}

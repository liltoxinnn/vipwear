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
    public void Un_nouveau_poste_part_de_l_espace_retenu_par_le_magasin()
    {
        // 2,8 mm : la valeur réglée par le magasin sur sa 617-R58P.
        Assert.Equal(2.8, new ReglagesEtiquettes().EspaceMm);
        Assert.Equal(182, BandeEtiquettes.Pas(new ReglagesEtiquettes { NomImprimante = "POS-58 R58P" }));
        Assert.Equal(PasMagasin, BandeEtiquettes.Pas(R58P));
    }

    [Theory]
    [InlineData(4, 2)]
    [InlineData(5, 3)]
    [InlineData(6, 3.4)]
    [InlineData(7, 3.2)]
    [InlineData(8, 2.9)]
    public void Les_anciens_espaces_imposes_d_office_deviennent_celui_du_magasin(int version, double espace)
    {
        var anciens = ReglagesEtiquettes.DepuisJson(
            $$"""{ "Version": {{version}}, "NomImprimante": "POS-58 R58P", "LargeurMm": 40, "HauteurMm": 20, "EspaceMm": {{espace.ToString(System.Globalization.CultureInfo.InvariantCulture)}} }""");

        Assert.Equal(2.8, anciens.EspaceMm);

        // Un espace choisi sous la version 8 est gardé.
        Assert.Equal(3.0, ReglagesEtiquettes.DepuisJson(
            """{ "Version": 8, "NomImprimante": "POS-58 R58P", "LargeurMm": 40, "HauteurMm": 20, "EspaceMm": 3 }""").EspaceMm);

        // Réglé depuis, même à 3 mm, il est gardé.
        Assert.Equal(3, ReglagesEtiquettes.DepuisJson((R58P with { EspaceMm = 3 }).VersJson()).EspaceMm);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(6)]
    public void Le_texte_reste_trop_bas_des_versions_5_et_6_remonte_de_8_mm_une_fois(int version)
    {
        // Texte d'office (+3 mm), déjà obtenu : le papier était calé ainsi, et
        // le texte tombait 8 mm trop bas.
        var lus = ReglagesEtiquettes.DepuisJson(
            $$"""{ "Version": {{version}}, "NomImprimante": "POS-58 R58P", "LargeurMm": 40, "HauteurMm": 20, "EspaceMm": 3.2, "DecalageContenuAppliqueMm": 3 }""");

        Assert.Equal(11, lus.DecalageContenuEffectifMm);
        Assert.Equal(3, lus.DecalageContenuAppliqueMm);
        Assert.Equal(BandeEtiquettes.Pas(lus) - BandeEtiquettes.Points(8), BandeEtiquettes.AvanceDeRecalage(lus));

        // Une fois enregistré, il n'est plus touché.
        Assert.Equal(11, ReglagesEtiquettes.DepuisJson(lus.VersJson()).DecalageContenuEffectifMm);

        // Déplacement réglé à la main, déjà obtenu : la remontée reste de 8 mm.
        var hauts = ReglagesEtiquettes.DepuisJson(
            $$"""{ "Version": {{version}}, "NomImprimante": "POS-58 R58P", "LargeurMm": 40, "HauteurMm": 20, "DecalageContenuMm": 6, "DecalageContenuAppliqueMm": 6 }""");

        Assert.Equal(14, hauts.DecalageContenuEffectifMm);
        Assert.Equal(BandeEtiquettes.Pas(hauts) - BandeEtiquettes.Points(8), BandeEtiquettes.AvanceDeRecalage(hauts));
    }

    [Fact]
    public void L_ancien_mode_etiquettes_retenu_revient_a_l_imprimante_de_tickets()
    {
        // Essayé un jour : la 617-R58P imprimait ses commandes en caractères
        // au hasard. Le poste revient aux tickets sans perdre ses réglages.
        var lus = ReglagesEtiquettes.DepuisJson(
            """{ "Version": 7, "NomImprimante": "POS-58 R58P", "Type": "ModeEtiquettes58", "LargeurMm": 40, "HauteurMm": 20, "EspaceMm": 3.3, "DecalageHorizontalMm": 1, "DecalageContenuMm": 6, "DecalageContenuAppliqueMm": 2, "DecalageModeEtiquettesMm": 1 }""");

        Assert.Equal(TypeImprimanteEtiquettes.Tickets58, lus.Type);
        Assert.True(lus.SurImprimanteDeTickets);
        Assert.Equal("POS-58 R58P", lus.NomImprimante);
        Assert.Equal(3.3, lus.EspaceMm);
        Assert.Equal(1, lus.DecalageHorizontalMm);
        Assert.Equal(6, lus.DecalageContenuEffectifMm);
        Assert.Equal(2, lus.DecalageContenuAppliqueMm);
    }

    [Fact]
    public void Un_poste_qui_n_a_jamais_recale_le_papier_n_est_pas_touche()
    {
        var avant = ReglagesEtiquettes.DepuisJson(
            """{ "Version": 4, "NomImprimante": "POS-58 R58P", "LargeurMm": 40, "HauteurMm": 20 }""");
        var etiquettes = ReglagesEtiquettes.DepuisJson(
            """{ "Version": 6, "NomImprimante": "Xprinter XP-365B", "LargeurMm": 40, "HauteurMm": 20 }""");

        Assert.Equal(0, avant.DecalageContenuEffectifMm);
        Assert.Equal(0, etiquettes.DecalageContenuEffectifMm);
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
    public void D_office_l_etiquette_est_au_milieu_de_la_tete()
    {
        // Le rouleau de 40 mm n'a pas de place fixe dans le logement de 58 mm :
        // aucun décalage d'office, ◀ ▶ le règlent.
        var reglages = new ReglagesEtiquettes { NomImprimante = "POS-58 R58P" };

        Assert.Null(reglages.DecalageHorizontalMm);
        Assert.Equal(0, reglages.DecalageHorizontalEffectifMm);

        var (gris, largeur, _) = BandeEtiquettes.Assembler([Noire(1)], reglages);
        var gauche = (384 - 320) / 2;

        Assert.Equal(255, gris[0 * largeur + gauche - 1]);
        Assert.Equal(0, gris[0 * largeur + gauche]);
        Assert.Equal(0, gris[0 * largeur + gauche + 319]);
        Assert.Equal(255, gris[0 * largeur + gauche + 320]);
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

        // L'image couvre tout le pas, espace compris, pour que la règle se
        // lise où que tombe le bord de l'étiquette.
        Assert.Equal(320, reglage.Largeur);
        Assert.Equal(PasMagasin, reglage.Hauteur);
        Assert.Contains(reglage.Barres, b => b is { X: 0, Y: 0, Largeur: 320 });
        Assert.Contains(reglage.Barres, b => b.X == 0 && b.Y + b.Hauteur == 160 && b.Largeur == 320);
        Assert.Contains(reglage.Barres, b => b is { X: 0, Y: 0, Hauteur: 160 });
        Assert.Contains(reglage.Barres, b => b.X + b.Largeur == 320 && b.Hauteur == 160);
        Assert.Contains(reglage.Textes, t => t.Texte == "RÉGLAGE 3");
        Assert.All(reglage.Barres, b =>
        {
            Assert.InRange(b.X, 0, 320 - b.Largeur);
            Assert.InRange(b.Y, 0, PasMagasin - b.Hauteur);
        });
        Assert.All(reglage.Textes, t => Assert.InRange(t.Haut, 0, PasMagasin - t.Corps));
    }

    [Fact]
    public void La_regle_de_reglage_donne_la_correction_a_lire_au_bord_haut()
    {
        var reglage = CompositionEtiquette.Reglage(R58P, 1, BandeEtiquettes.Resolution);
        var trait = Math.Max(2, BandeEtiquettes.Points(0.3));

        TexteEtiquette Nombre(string texte) => Assert.Single(reglage.Textes, t => t.Texte == texte);

        // Chaque nombre juste sous son trait : « 0 » en haut du pas — l'étiquette
        // commence où il faut —, « ▼k » k mm plus bas — le texte est k mm trop
        // haut —, « ▲k » k mm avant la fin du pas — l'étiquette commence dans
        // le pas précédent, le texte est k mm trop bas.
        Assert.Equal(0, Nombre("0").Haut);

        for (var k = 1; k <= 11; k++)
        {
            Assert.Equal(BandeEtiquettes.Points(k), Nombre($"▼{k}").Haut);
            Assert.Contains(reglage.Barres, b => b is { X: 0 } && b.Y == BandeEtiquettes.Points(k) && b.Hauteur == trait);
        }

        for (var k = 2; k <= 10; k++)
        {
            Assert.Equal(PasMagasin - BandeEtiquettes.Points(k), Nombre($"▲{k}").Haut);
            Assert.Contains(reglage.Barres, b => b is { X: 0 } && b.Y == PasMagasin - BandeEtiquettes.Points(k) && b.Hauteur == trait);
        }

        // ▲1 remonte un peu pour tenir dans le pas ; ▲11 tomberait sur ▼11.
        Assert.InRange(Nombre("▲1").Haut, PasMagasin - BandeEtiquettes.Points(1) - 6, PasMagasin - Nombre("▲1").Corps);
        Assert.DoesNotContain(reglage.Textes, t => t.Texte is "▲11" or "▼12");
        Assert.Equal(1 + 11 + 10, reglage.Barres.Count(b => b.X == 0 && b.Largeur < BandeEtiquettes.Points(3) && b.Hauteur == trait));

        // Deux colonnes : dans chacune, les chiffres ne se touchent pas (ils
        // occupent, en Arial, de 18 à 92 % du corps sous le haut de leur
        // ligne), et ils laissent la place aux textes.
        var nombres = reglage.Textes.Where(t => t.X < BandeEtiquettes.Points(8)).ToList();
        Assert.Equal(2, nombres.Select(n => n.X).Distinct().Count());

        foreach (var colonne in nombres.GroupBy(n => n.X))
        {
            var ordonnes = colonne.OrderBy(n => n.Haut).ToList();
            Assert.All(ordonnes.Zip(ordonnes.Skip(1)), paire =>
                Assert.True(paire.First.Haut + 0.92 * paire.First.Corps < paire.Second.Haut + 0.18 * paire.Second.Corps,
                    $"{paire.First.Texte} et {paire.Second.Texte} se chevauchent"));
        }

        Assert.All(nombres, n => Assert.True(n.X + n.Largeur <= reglage.Textes.Single(t => t.Texte == "RÉGLAGE 1").X));
        Assert.Contains(reglage.Textes, t => t.Texte == "en haut de la n° 2");
    }

    [Fact]
    public void Sur_une_imprimante_de_tickets_l_etiquette_garde_2_mm_de_blanc_en_haut_et_en_bas()
    {
        // L'impression peut tomber un millimètre trop haut ou trop bas : le
        // code-barres et ses chiffres restent sur l'étiquette.
        var article = new ArticleEtiquette("Jean slim", string.Empty, 2500m, "2000000000640");

        foreach (var magasin in new[] { true, false })
        {
            var mise = CompositionEtiquette.Composer(
                article, "VIP MEN'S STORE", "DA", R58P with { AfficherMagasin = magasin }, BandeEtiquettes.Resolution);
            var marge = BandeEtiquettes.Points(2);

            Assert.All(mise.Textes, t => Assert.InRange(t.Haut, marge, mise.Hauteur - marge - t.Corps));
            Assert.All(mise.Barres, b => Assert.InRange(b.Y, marge, mise.Hauteur - marge - b.Hauteur));
            Assert.True(mise.Barres.Min(b => b.Hauteur) >= BandeEtiquettes.Points(4.5));
            Assert.Equal(magasin, mise.Textes.Any(t => t.Texte == "VIP MEN'S STORE"));
        }
    }

    // ------------------------------------------------------------------
    // Réglages retenus
    // ------------------------------------------------------------------

    [Fact]
    public void Aucune_correction_du_texte_d_office()
    {
        // Le papier d'une imprimante de tickets est où il est : la règle dit
        // de combien le déplacer.
        Assert.Equal(0, new ReglagesEtiquettes { NomImprimante = "POS-58 R58P" }.DecalageContenuEffectifMm);
        Assert.Equal(0, BandeEtiquettes.AvanceDeRecalage(new ReglagesEtiquettes { NomImprimante = "POS-58 R58P" }));
        Assert.Equal(0, new ReglagesEtiquettes { NomImprimante = "Xprinter XP-365B" }.DecalageContenuEffectifMm);
    }

    [Fact]
    public void L_etiquette_de_reglage_affiche_le_cote_et_la_hauteur_du_texte()
    {
        // Sur une photo des étiquettes de réglage, on lit d'un coup les deux
        // réglages en cours.
        var reglage = CompositionEtiquette.Reglage(
            R58P with { DecalageHorizontalMm = -4, DecalageContenuMm = 3 }, 1, BandeEtiquettes.Resolution);

        Assert.Contains(reglage.Textes, t => t.Texte == "Côté -4 mm   Texte +3 mm");
    }

    [Fact]
    public void Le_deplacement_du_texte_reste_retenu_tel_que_regle()
    {
        // Le magasin règle ▲4 : relu, il affiche toujours ▲4, imprimé ou non.
        var regle = R58P with { DecalageContenuMm = 4, DecalageContenuAppliqueMm = 0 };
        var relu = ReglagesEtiquettes.DepuisJson(regle.VersJson());

        Assert.Equal(4, relu.DecalageContenuEffectifMm);
        Assert.Equal(0, relu.DecalageContenuAppliqueMm);
        Assert.Equal(PasMagasin - BandeEtiquettes.Points(4), BandeEtiquettes.AvanceDeRecalage(relu));

        // Une fois imprimé, il est obtenu : toujours affiché, plus rien à recaler.
        var imprime = ReglagesEtiquettes.DepuisJson((relu with { DecalageContenuAppliqueMm = 4 }).VersJson());

        Assert.Equal(4, imprime.DecalageContenuEffectifMm);
        Assert.Equal(0, BandeEtiquettes.AvanceDeRecalage(imprime));
    }

    [Fact]
    public void Monter_le_texte_ne_se_bloque_plus_a_12_mm()
    {
        // Version 7 : +12 mm réglés et obtenus, la borne d'alors ; ▲ ne
        // répondait plus. Le réglage est gardé, et peut encore monter.
        var lus = ReglagesEtiquettes.DepuisJson(
            """{ "Version": 7, "NomImprimante": "POS-58 R58P", "LargeurMm": 40, "HauteurMm": 20, "EspaceMm": 3, "DecalageContenuMm": 12, "DecalageContenuAppliqueMm": 12 }""");

        Assert.Equal(12, lus.DecalageContenuEffectifMm);
        Assert.Equal(0, BandeEtiquettes.AvanceDeRecalage(lus));

        var monte = (lus with { DecalageContenuMm = 15 }).Normaliser();
        Assert.Equal(15, monte.DecalageContenuMm);
        Assert.Equal(BandeEtiquettes.Pas(monte) - BandeEtiquettes.Points(3), BandeEtiquettes.AvanceDeRecalage(monte));

        // Seul l'écart compte, ramené au pas : monter de 25 revient à monter de 2.
        Assert.Equal(
            BandeEtiquettes.AvanceDeRecalage(R58P with { DecalageContenuMm = 2 }),
            BandeEtiquettes.AvanceDeRecalage(R58P with { DecalageContenuMm = 25 }));
        Assert.Equal(40, (R58P with { DecalageContenuMm = 90 }).Normaliser().DecalageContenuMm);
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

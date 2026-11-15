using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GestionMagasin.App.Impression;
using GestionMagasin.App.Services;
using GestionMagasin.Application.DTOs;
using GestionMagasin.Application.Impression;
using Microsoft.Extensions.Logging;

namespace GestionMagasin.App.ViewModels.Dialogues;

/// <summary>Article de la liste, avec le nombre d'étiquettes à lui imprimer.</summary>
public partial class LigneEtiquette : ObservableObject
{
    /// <summary>Au-delà, c'est une faute de frappe.</summary>
    public const int NombreMaximal = 999;

    public required int VarianteId { get; init; }

    public required string Nom { get; init; }

    public required string Taille { get; init; }

    public required string Couleur { get; init; }

    public required string? CodeBarres { get; init; }

    public required decimal Prix { get; init; }

    public required int Stock { get; init; }

    /// <summary>Taille et couleur, telles qu'imprimées.</summary>
    public string Detail => CompositionEtiquette.Detail(Taille, Couleur);

    public ArticleEtiquette Article => new(Nom, Detail, Prix, CodeBarres ?? string.Empty);

    [ObservableProperty]
    private int _nombre;

    /// <summary>Une étiquette de plus pour cet article.</summary>
    [RelayCommand]
    private void Plus() => Nombre++;

    /// <summary>Une étiquette de moins pour cet article, jamais en dessous de zéro.</summary>
    [RelayCommand]
    private void Moins() => Nombre = Math.Max(0, Nombre - 1);

    partial void OnNombreChanged(int value)
    {
        if (value < 0)
        {
            Nombre = 0;
        }
        else if (value > NombreMaximal)
        {
            Nombre = NombreMaximal;
        }
    }
}

/// <summary>Sorte d'imprimante proposée dans la liste.</summary>
public sealed record ChoixTypeImprimante(TypeImprimanteEtiquettes Valeur, string Libelle);

/// <summary>
/// Impression des étiquettes code-barres des déclinaisons d'un produit.
///
/// Tout se règle ici, au moment où l'on imprime : l'imprimante, la taille des
/// étiquettes et ce qu'elles portent. Le choix est retenu pour le poste.
/// </summary>
public partial class VueModeleEtiquettes : VueModeleBase
{
    private readonly IServiceImpressionEtiquettes _impression;

    /// <summary>Numéro de la dernière demande d'aperçu : seule la plus récente s'affiche.</summary>
    private int _apercuDemande;

    /// <summary>Numéro de la dernière vérification du format du pilote.</summary>
    private int _formatDemande;

    public VueModeleEtiquettes(
        IServiceImpressionEtiquettes impression,
        IServiceDialogue dialogue,
        ILogger<VueModeleEtiquettes> journal)
        : base(dialogue, journal)
    {
        _impression = impression;
    }

    public override string Titre => "Étiquettes code-barres";

    public ObservableCollection<LigneEtiquette> Lignes { get; } = [];

    public ObservableCollection<string> Imprimantes { get; } = [];

    public IReadOnlyList<ChoixTypeImprimante> Types { get; } =
    [
        new(TypeImprimanteEtiquettes.Etiquettes, "Imprimante d'étiquettes"),
        new(TypeImprimanteEtiquettes.Tickets58, "Imprimante de tickets 58 mm"),
        new(TypeImprimanteEtiquettes.Tickets80, "Imprimante de tickets 80 mm"),
        new(TypeImprimanteEtiquettes.ModeEtiquettes58, "Tickets et étiquettes 58 mm, mode étiquettes")
    ];

    /// <summary>Vrai pendant le chargement des réglages : le type retenu ne doit pas être redeviné.</summary>
    private bool _chargement;

    /// <summary>
    /// Déplacement du texte déjà obtenu en recalant le papier : l'impression
    /// suivante ne recale que la différence avec le réglage affiché.
    /// </summary>
    private double _decalageApplique;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SurImprimanteDeTickets))]
    [NotifyPropertyChangedFor(nameof(EnModeEtiquettes))]
    [NotifyPropertyChangedFor(nameof(EtatImprimante))]
    private TypeImprimanteEtiquettes _typeChoisi;

    /// <summary>
    /// Vrai quand les étiquettes sortent d'une imprimante de tickets qui ne les
    /// voit pas : la position se règle à la règle.
    /// </summary>
    public bool SurImprimanteDeTickets =>
        TypeChoisi is TypeImprimanteEtiquettes.Tickets58 or TypeImprimanteEtiquettes.Tickets80;

    /// <summary>Vrai quand l'imprimante cale elle-même les étiquettes (TSPL) : seul un réglage fin reste.</summary>
    public bool EnModeEtiquettes => TypeChoisi == TypeImprimanteEtiquettes.ModeEtiquettes58;

    /// <summary>En mode étiquettes, déplacement fin du contenu : vers le haut (positif) ou le bas.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LibelleDecalageModeEtiquettes))]
    private double _decalageModeEtiquettesMm;

    public string LibelleDecalageModeEtiquettes => DecalageModeEtiquettesMm switch
    {
        > 0 => "▲ " + Millimetres(DecalageModeEtiquettesMm),
        < 0 => "▼ " + Millimetres(-DecalageModeEtiquettesMm),
        _ => Millimetres(0)
    };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LibelleEspace))]
    private double _espaceMm = ReglagesEtiquettes.EspaceParDefaut;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LibelleDecalageHorizontal))]
    private double _decalageHorizontalMm;

    /// <summary>
    /// Déplacement du contenu de chaque étiquette : vers le haut (positif) ou
    /// vers le bas (négatif), en millimètres.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LibelleDecalageContenu))]
    private double _decalageContenuMm;

    public string LibelleDecalageContenu => DecalageContenuMm switch
    {
        > 0 => "▲ " + Millimetres(DecalageContenuMm),
        < 0 => "▼ " + Millimetres(-DecalageContenuMm),
        _ => Millimetres(0)
    };

    public string LibelleEspace => Millimetres(EspaceMm);

    public string LibelleDecalageHorizontal => Millimetres(DecalageHorizontalMm);


    private static string Millimetres(double valeur) =>
        valeur.ToString("0.0", System.Globalization.CultureInfo.GetCultureInfo("fr-FR")) + " mm";

    [ObservableProperty]
    private bool _afficherDetail;
    [ObservableProperty]
    private string _nomProduit = string.Empty;

    [ObservableProperty]
    private LigneEtiquette? _ligneSelectionnee;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EtatImprimante))]
    private string? _imprimanteChoisie;

    [ObservableProperty]
    private int _largeurMm = ReglagesEtiquettes.LargeurParDefaut;

    [ObservableProperty]
    private int _hauteurMm = ReglagesEtiquettes.HauteurParDefaut;

    [ObservableProperty]
    private bool _afficherPrix = true;

    [ObservableProperty]
    private bool _afficherMagasin = true;

    /// <summary>Nombre à donner d'un coup à tous les articles.</summary>
    [ObservableProperty]
    private int _nombrePourTous = 1;

    [ObservableProperty]
    private BitmapSource? _apercu;

    /// <summary>Pourquoi l'étiquette ne peut pas être imprimée, s'il y a lieu.</summary>
    [ObservableProperty]
    private string? _problemeApercu;

    /// <summary>
    /// Désaccord entre la taille des étiquettes et le papier du pilote de
    /// l'imprimante, avec la marche à suivre ; rien quand ils s'accordent.
    /// </summary>
    [ObservableProperty]
    private string? _problemeFormat;

    /// <summary>Nombre total d'étiquettes demandées.</summary>
    public int Total => Lignes.Sum(l => l.Nombre);

    public string LibelleImprimer => Total switch
    {
        0 => "Imprimer",
        1 => "Imprimer 1 étiquette",
        _ => $"Imprimer {Total} étiquettes"
    };

    public string EtatImprimante => Imprimantes.Count == 0
        ? "Windows ne signale aucune imprimante. Installez le pilote de l'imprimante d'étiquettes, puis appuyez sur Actualiser."
        : ImprimanteChoisie is null
            ? "Choisissez l'imprimante d'étiquettes. Le choix est retenu pour ce poste."
            : EnModeEtiquettes
                ? "L'imprimante repère elle-même l'espace entre deux étiquettes : chacune est calée au bord, " +
                  "quel que soit l'endroit où le papier s'était arrêté. Après un changement de rouleau, appuyez " +
                  "sur « Essayer le mode étiquettes » : l'imprimante remesure les étiquettes."
            : SurImprimanteDeTickets
                ? "Les étiquettes partent directement, au pas exact du rouleau, sans blanc avant la première. " +
                  "Une imprimante de tickets ne voit pas les étiquettes : si le texte tombe trop haut ou trop " +
                  "bas, montez-le ou descendez-le ci-dessous. L'impression suivante recale le papier une fois ; " +
                  "ensuite, toutes les étiquettes sortent pareilles. Évitez le bouton d'avance du papier."
                : "Réglez la même taille d'étiquette dans les préférences de l'imprimante, dans Windows.";

    /// <summary>Ce qui a été imprimé, une fois la fenêtre fermée.</summary>
    public string? CompteRendu { get; private set; }

    public event EventHandler<bool>? FermetureDemandee;

    /// <summary>Prépare la liste des déclinaisons à étiqueter.</summary>
    /// <param name="nomProduit">Produit affiché en tête de fenêtre.</param>
    /// <param name="variantes">Déclinaisons proposées ; les désactivées sont écartées.</param>
    /// <param name="nombres">
    /// Nombre d'étiquettes proposé par déclinaison. À défaut, une par article
    /// en stock : c'est ce qu'il faut pour étiqueter le rayon.
    /// </param>
    public void Preparer(
        string nomProduit,
        IEnumerable<VarianteDto> variantes,
        IReadOnlyDictionary<int, int>? nombres = null)
    {
        NomProduit = nomProduit;

        var reglages = _impression.Reglages;

        _chargement = true;

        LargeurMm = reglages.LargeurMm;
        HauteurMm = reglages.HauteurMm;
        AfficherPrix = reglages.AfficherPrix;
        AfficherMagasin = reglages.AfficherMagasin;
        AfficherDetail = reglages.AfficherDetail;
        EspaceMm = reglages.EspaceMm;
        DecalageHorizontalMm = reglages.DecalageHorizontalEffectifMm;
        DecalageContenuMm = reglages.DecalageContenuEffectifMm;
        _decalageApplique = reglages.DecalageContenuAppliqueMm;
        DecalageModeEtiquettesMm = reglages.DecalageModeEtiquettesMm;

        RemplirImprimantes(reglages.NomImprimante);
        ImprimanteChoisie = reglages.NomImprimante;
        TypeChoisi = reglages.TypeEffectif;

        _chargement = false;

        foreach (var ligne in Lignes)
        {
            ligne.PropertyChanged -= SurLigneModifiee;
        }

        Lignes.Clear();

        foreach (var variante in variantes.Where(v => v.Actif).OrderBy(v => v.Couleur).ThenBy(v => v.OrdreTaille))
        {
            var ligne = new LigneEtiquette
            {
                VarianteId = variante.Id,
                Nom = variante.ProduitNom,
                Taille = variante.Taille,
                Couleur = variante.Couleur,
                CodeBarres = variante.CodeBarres,
                Prix = variante.PrixVente,
                Stock = variante.QuantiteDisponible,
                Nombre = nombres is not null
                    ? nombres.GetValueOrDefault(variante.Id)
                    : Math.Max(0, variante.QuantiteDisponible)
            };

            ligne.PropertyChanged += SurLigneModifiee;
            Lignes.Add(ligne);
        }

        LigneSelectionnee = Lignes.FirstOrDefault(l => l.Nombre > 0) ?? Lignes.FirstOrDefault();

        SignalerTotal();
    }

    private void SurLigneModifiee(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LigneEtiquette.Nombre))
        {
            SignalerTotal();
        }
    }

    private void SignalerTotal()
    {
        OnPropertyChanged(nameof(Total));
        OnPropertyChanged(nameof(LibelleImprimer));
    }

    private void RemplirImprimantes(string? aConserver)
    {
        Imprimantes.Clear();

        foreach (var nom in _impression.ListerImprimantes())
        {
            Imprimantes.Add(nom);
        }

        if (aConserver is not null && !Imprimantes.Contains(aConserver))
        {
            Imprimantes.Add(aConserver);
        }

        OnPropertyChanged(nameof(EtatImprimante));
    }

    private ReglagesEtiquettes ReglagesSaisis() => new ReglagesEtiquettes
    {
        NomImprimante = ImprimanteChoisie,
        LargeurMm = LargeurMm,
        HauteurMm = HauteurMm,
        AfficherPrix = AfficherPrix,
        AfficherMagasin = AfficherMagasin,
        AfficherDetail = AfficherDetail,
        Type = TypeChoisi,
        EspaceMm = EspaceMm,
        DecalageHorizontalMm = DecalageHorizontalMm,
        DecalageContenuMm = DecalageContenuMm,
        DecalageContenuAppliqueMm = _decalageApplique,
        DecalageModeEtiquettesMm = DecalageModeEtiquettesMm
    }.Normaliser();

    /// <summary>
    /// Retient les réglages après une impression réussie : le déplacement du
    /// texte est désormais obtenu, la prochaine impression ne recale rien.
    /// </summary>
    private void RetenirApresImpression(ReglagesEtiquettes reglages)
    {
        // Seule une imprimante de tickets a recalé le papier.
        if (reglages.SurImprimanteDeTickets)
        {
            _decalageApplique = reglages.DecalageContenuEffectifMm;
        }

        try
        {
            _impression.Enregistrer(reglages with { DecalageContenuAppliqueMm = _decalageApplique });
        }
        catch (Exception erreur) when (erreur is IOException or UnauthorizedAccessException)
        {
            Journal.LogWarning(erreur, "Réglages des étiquettes non enregistrés.");
        }
    }

    // ------------------------------------------------------------------
    // Aperçu
    // ------------------------------------------------------------------

    partial void OnLigneSelectionneeChanged(LigneEtiquette? value) => _ = ActualiserApercuAsync();

    partial void OnLargeurMmChanged(int value)
    {
        _ = ActualiserApercuAsync();
        _ = VerifierFormatAsync();
    }

    partial void OnHauteurMmChanged(int value)
    {
        _ = ActualiserApercuAsync();
        _ = VerifierFormatAsync();
    }

    partial void OnImprimanteChoisieChanged(string? value)
    {
        // Une autre imprimante choisie à la main : sa sorte est devinée à son
        // nom — « POS-58 R58P » est une imprimante de tickets de 58 mm — et
        // elle reçoit le décalage d'office de cette sorte.
        if (!_chargement && value is not null)
        {
            TypeChoisi = ReglagesEtiquettes.Deviner(value);

            var parDefaut = new ReglagesEtiquettes { NomImprimante = value };
            DecalageHorizontalMm = parDefaut.DecalageHorizontalEffectifMm;
            DecalageContenuMm = parDefaut.DecalageContenuEffectifMm;

            // Autre imprimante, autre papier : rien n'y a encore été recalé.
            _decalageApplique = 0;
        }

        _ = VerifierFormatAsync();
    }

    /// <summary>
    /// Demande au pilote sur quel papier il imprimera. Fait en arrière-plan :
    /// certains pilotes mettent une demi-seconde à répondre.
    /// </summary>
    private async Task VerifierFormatAsync()
    {
        var demande = ++_formatDemande;
        var reglages = ReglagesSaisis();

        string? probleme;

        try
        {
            probleme = await Task.Run(() => _impression.VerifierFormat(reglages)).ConfigureAwait(true);
        }
        catch (Exception erreur) when (erreur is not OutOfMemoryException)
        {
            Journal.LogDebug(erreur, "Format du pilote non vérifié.");
            probleme = null;
        }

        if (demande == _formatDemande)
        {
            ProblemeFormat = probleme;
        }
    }

    partial void OnAfficherPrixChanged(bool value) => _ = ActualiserApercuAsync();

    partial void OnAfficherMagasinChanged(bool value) => _ = ActualiserApercuAsync();

    partial void OnAfficherDetailChanged(bool value) => _ = ActualiserApercuAsync();

    partial void OnTypeChoisiChanged(TypeImprimanteEtiquettes value)
    {
        _ = VerifierFormatAsync();
        _ = ActualiserApercuAsync();
    }

    /// <summary>
    /// Redessine l'étiquette de l'article sélectionné. Une étiquette
    /// impossible ne déclenche pas de message : la raison s'affiche à la
    /// place de l'aperçu, pendant qu'on règle la taille.
    /// </summary>
    private async Task ActualiserApercuAsync()
    {
        var demande = ++_apercuDemande;
        var ligne = LigneSelectionnee;

        if (ligne is null)
        {
            Apercu = null;
            ProblemeApercu = null;
            return;
        }

        BitmapSource? image = null;
        string? probleme = null;

        try
        {
            image = await _impression.ApercuAsync(ligne.Article, ReglagesSaisis()).ConfigureAwait(true);
        }
        catch (EtiquetteImpossibleException erreur)
        {
            probleme = erreur.Message;
        }
        catch (Exception erreur) when (erreur is not OutOfMemoryException)
        {
            Journal.LogWarning(erreur, "Aperçu d'étiquette impossible.");
            probleme = "L'aperçu n'a pas pu être dessiné.";
        }

        if (demande != _apercuDemande)
        {
            return;
        }

        Apercu = image;
        ProblemeApercu = probleme;
    }

    // ------------------------------------------------------------------
    // Commandes
    // ------------------------------------------------------------------

    // ------------------------------------------------------------------
    // Position sur une imprimante de tickets
    // ------------------------------------------------------------------

    private const double PasDecalage = 1.0;

    private const double PasEspace = 0.1;

    /// <summary>L'impression part vers la gauche de l'étiquette.</summary>
    [RelayCommand]
    private void DecalerAGauche() => DecalageHorizontalMm = Borne(DecalageHorizontalMm - PasDecalage, -20, 20);

    [RelayCommand]
    private void DecalerADroite() => DecalageHorizontalMm = Borne(DecalageHorizontalMm + PasDecalage, -20, 20);

    /// <summary>Le contenu de chaque étiquette remonte d'un millimètre.</summary>
    [RelayCommand]
    private void MonterContenu() =>
        DecalageContenuMm = Borne(
            DecalageContenuMm + PasDecalage, -ReglagesEtiquettes.DecalageContenuMaximal,
            ReglagesEtiquettes.DecalageContenuMaximal);

    /// <summary>Le contenu de chaque étiquette descend d'un millimètre.</summary>
    [RelayCommand]
    private void DescendreContenu() =>
        DecalageContenuMm = Borne(
            DecalageContenuMm - PasDecalage, -ReglagesEtiquettes.DecalageContenuMaximal,
            ReglagesEtiquettes.DecalageContenuMaximal);

    /// <summary>En mode étiquettes, le contenu remonte d'un millimètre.</summary>
    [RelayCommand]
    private void MonterModeEtiquettes() =>
        DecalageModeEtiquettesMm = Borne(
            DecalageModeEtiquettesMm + PasDecalage, -ReglagesEtiquettes.DecalageModeEtiquettesMaximal,
            ReglagesEtiquettes.DecalageModeEtiquettesMaximal);

    /// <summary>En mode étiquettes, le contenu descend d'un millimètre.</summary>
    [RelayCommand]
    private void DescendreModeEtiquettes() =>
        DecalageModeEtiquettesMm = Borne(
            DecalageModeEtiquettesMm - PasDecalage, -ReglagesEtiquettes.DecalageModeEtiquettesMaximal,
            ReglagesEtiquettes.DecalageModeEtiquettesMaximal);

    [RelayCommand]
    private void EspaceMoins() => EspaceMm = Borne(EspaceMm - PasEspace, 0, 10);

    [RelayCommand]
    private void EspacePlus() => EspaceMm = Borne(EspaceMm + PasEspace, 0, 10);

    private static double Borne(double valeur, double minimum, double maximum) =>
        Math.Round(Math.Clamp(valeur, minimum, maximum), 1);

    /// <summary>
    /// Imprime cinq étiquettes de réglage, cadre et règle : le nombre lu au
    /// bord haut est la correction à faire. Les réglages en cours sont retenus
    /// aussitôt, pour que la série suivante parte de là.
    /// </summary>
    [RelayCommand]
    private async Task ImprimerReglageAsync()
    {
        if (ImprimanteChoisie is null)
        {
            Dialogue.Avertir("Choisissez d'abord l'imprimante dans la liste.", "Aucune imprimante");
            return;
        }

        var reglages = ReglagesSaisis();

        EstOccupe = true;

        try
        {
            await _impression.ImprimerReglageAsync(reglages).ConfigureAwait(true);
        }
        catch (ImpressionEtiquettesException erreur)
        {
            Journal.LogWarning(erreur, "Réglage des étiquettes non imprimé.");
            Dialogue.Avertir(erreur.Message, "Réglage non imprimé");
            return;
        }
        finally
        {
            EstOccupe = false;
        }

        RetenirApresImpression(reglages);
    }

    /// <summary>
    /// Essaie le mode étiquettes : l'imprimante mesure ses étiquettes, puis en
    /// sort deux encadrées si elle comprend les commandes TSPL. Le magasin dit
    /// ce qu'il voit ; le mode est retenu s'il a marché.
    /// </summary>
    [RelayCommand]
    private async Task EssayerModeEtiquettesAsync()
    {
        if (ImprimanteChoisie is null)
        {
            Dialogue.Avertir("Choisissez d'abord l'imprimante dans la liste.", "Aucune imprimante");
            return;
        }

        var reglages = ReglagesSaisis();

        EstOccupe = true;

        try
        {
            await _impression.EssayerModeEtiquettesAsync(reglages).ConfigureAwait(true);
        }
        catch (ImpressionEtiquettesException erreur)
        {
            Journal.LogWarning(erreur, "Essai du mode étiquettes non imprimé.");
            Dialogue.Avertir(erreur.Message, "Essai non imprimé");
            return;
        }
        finally
        {
            EstOccupe = false;
        }

        if (EnModeEtiquettes)
        {
            return;
        }

        var reussi = Dialogue.Confirmer(
            "L'imprimante a d'abord avancé quelques étiquettes pour les mesurer.\n\n" +
            "Sont ensuite sorties deux étiquettes « ESSAI 1 » et « ESSAI 2 », avec un cadre au bord de " +
            "chacune ? Répondez Oui : l'imprimante cale désormais elle-même chaque étiquette.\n\n" +
            "Elle a imprimé des lignes de texte (« SIZE 48 mm… ») ? Répondez Non : elle ne connaît pas ce " +
            "mode, les étiquettes restent réglées à la règle.",
            "Essai du mode étiquettes");

        if (reussi)
        {
            TypeChoisi = TypeImprimanteEtiquettes.ModeEtiquettes58;
            RetenirApresImpression(ReglagesSaisis());
        }
    }

    [RelayCommand]
    private void ActualiserImprimantes()
    {
        var choisie = ImprimanteChoisie;

        RemplirImprimantes(choisie);
        ImprimanteChoisie = choisie;
    }

    /// <summary>Une étiquette par article en stock : pour étiqueter le rayon.</summary>
    [RelayCommand]
    private void UneParArticleEnStock()
    {
        foreach (var ligne in Lignes)
        {
            ligne.Nombre = Math.Max(0, ligne.Stock);
        }
    }

    [RelayCommand]
    private void UneDeChaque()
    {
        foreach (var ligne in Lignes)
        {
            ligne.Nombre = 1;
        }
    }

    /// <summary>Le même nombre d'étiquettes pour tous les articles.</summary>
    [RelayCommand]
    private void AppliquerATous()
    {
        var nombre = Math.Clamp(NombrePourTous, 0, LigneEtiquette.NombreMaximal);

        foreach (var ligne in Lignes)
        {
            ligne.Nombre = nombre;
        }
    }

    [RelayCommand]
    private void Aucune()
    {
        foreach (var ligne in Lignes)
        {
            ligne.Nombre = 0;
        }
    }

    [RelayCommand]
    private async Task ImprimerAsync()
    {
        if (ImprimanteChoisie is null)
        {
            Dialogue.Avertir(
                "Choisissez d'abord l'imprimante d'étiquettes dans la liste.",
                "Aucune imprimante");

            return;
        }

        if (Total == 0)
        {
            Dialogue.Avertir(
                "Indiquez, dans la colonne « Étiquettes », combien en imprimer pour au moins un article.",
                "Aucune étiquette demandée");

            return;
        }

        var reglages = ReglagesSaisis();

        // Le pilote imprimerait sur un autre papier : les étiquettes
        // sortiraient décalées. On le dit avant de gâcher le rouleau.
        var format = await Task.Run(() => _impression.VerifierFormat(reglages)).ConfigureAwait(true);

        ProblemeFormat = format;

        if (format is not null
            && !Dialogue.Confirmer(
                format + Environment.NewLine + Environment.NewLine + "Imprimer quand même ?",
                "Taille du papier de l'imprimante"))
        {
            return;
        }

        var demandes = Lignes
            .Where(l => l.Nombre > 0)
            .Select(l => new DemandeEtiquettes(l.Article, l.Nombre))
            .ToList();

        var imprimees = 0;

        EstOccupe = true;

        try
        {
            imprimees = await _impression.ImprimerAsync(demandes, reglages).ConfigureAwait(true);
        }
        catch (Exception erreur) when (erreur is ImpressionEtiquettesException or EtiquetteImpossibleException)
        {
            Journal.LogWarning(erreur, "Étiquettes non imprimées.");
            Dialogue.Avertir(erreur.Message, "Étiquettes non imprimées");

            return;
        }
        catch (Exception erreur) when (erreur is not OutOfMemoryException)
        {
            Journal.LogError(erreur, "Étiquettes : incident pendant l'impression.");
            Dialogue.Avertir(
                "Les étiquettes n'ont pas pu être imprimées. Vérifiez que l'imprimante est allumée, " +
                "branchée et approvisionnée en étiquettes.",
                "Étiquettes non imprimées");

            return;
        }
        finally
        {
            EstOccupe = false;
        }

        // L'imprimante et la taille qui viennent de servir sont retenues :
        // la prochaine fois, il n'y aura qu'à appuyer sur Imprimer.
        RetenirApresImpression(reglages);

        // Pas de message à valider : la fenêtre se ferme, et l'écran qui l'a
        // ouverte affiche ce compte rendu dans sa barre d'état.
        CompteRendu = imprimees == 1
            ? $"1 étiquette envoyée à « {ImprimanteChoisie} »."
            : $"{imprimees} étiquettes envoyées à « {ImprimanteChoisie} ».";

        FermetureDemandee?.Invoke(this, true);
    }

    [RelayCommand]
    private void Annuler() => FermetureDemandee?.Invoke(this, false);
}

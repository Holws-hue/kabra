using System;
using System.Collections.Generic;
using System.Linq;
using Android.Widget;
using Android.Views;
using Microsoft.Xna.Framework;
using Intersect.Client.General;
using Intersect.Client.Entities;
using Intersect.Enums;
using Intersect.GameObjects;
using Intersect.Network.Packets.Server;

namespace Intersect.Client.Core;

public static partial class AndroidBridge
{
    private const string BestiaryTarget = "KABRA_BESTIARY_V1:";
    private const string BestiaryHeader = "[KABRA_BESTIARY_V1]";
    private static readonly Guid[] BestiaryCatalog =
    {
        new("07661b3f-3057-4c95-8271-172dea57748d"),
        new("5145d225-11c9-4bcd-a11e-e5552429f132"),
        new("342b2bb5-e243-48ef-a0fa-7a18c5c2b382"),
        new("c1e2b6bc-afae-4511-b1c8-fa9e89e785fc"),
        new("a5363988-387a-4fad-ad68-7ec9a35a07d3"),
        new("18bf6138-219c-4761-85fd-4fcad3be075c"),
        new("f25a2986-43f0-4a63-9a80-9781f7254946"),
        new("6420e486-bc96-40c6-a9a6-5ef737ef2efd"),
        new("14d1f98f-06e8-4180-9844-883353c88eab"),
        new("41acc6a4-b6bd-4bc2-b44c-cebc468fd264"),
        new("28392053-4a48-48b2-bc55-b8ad8f6e1463"),
        new("7e957b0e-af9b-4747-abf2-090b11b91040"),
        new("2d5058cb-2b9e-4531-918f-fabd742c0d27"),
        new("21b24eae-5885-4122-a49c-7d13bc8f0ba5"),
        new("64f1b900-7606-4ceb-a8d1-d35d63ea872c"),
        new("8221494c-4c1a-46b2-96c3-5bcc7df3ea47"),
        new("0f7dc82e-0b45-448c-a74d-d0e6d3a90cd7"),
        new("f4ac9645-81f3-4a3e-81fd-91df800ba877"),
        new("7bc5f6f0-309f-4f01-94cf-e11319fc9f0d"),
        new("eeb51acc-b77d-4a6c-920a-6ae5f59806a2"),
        new("b4ec79fc-c691-4cc2-9072-fc82c33d6759"),
        new("25936e52-0a91-4e9a-b205-61d35314296b"),
        new("78c87c55-c9d1-4945-9394-7e4111b0d508"),
        new("b68df75c-3671-40d9-8e93-71a1fa9beb7a"),
        new("c6a24833-f72b-4c6e-acca-b2ac40d38a77"),
        new("502a8026-0266-4865-afeb-912c3f8f4172"),
        new("08cd8612-4fa4-440c-bcd8-531ca2a44e4e"),
        new("36013028-332e-4e8e-bc17-db716faa6858"),
        new("7e72a769-9475-4c46-a4c8-86b2444e871f"),
        new("678e7dec-5b8b-4b8f-89fb-023c574d6d20"),
        new("10bf4482-56e3-42d8-9e8e-4484bfd4dc52"),
        new("7fd3485b-e644-4a6d-b529-41d70551669c"),
        new("c2006b1e-86f5-4ef0-9662-6070195375d0"),
        new("a6644d9c-d494-405c-8ee8-a303283c4a86"),
        new("85e9c5a7-afda-4333-bd52-ab4e7cdc9e89"),
        new("9599886b-4fe2-4cdf-828e-cab4a9c7ed01"),
        new("08448c9e-ad9a-406b-b6c8-63d70fc462b7"),
        new("b93ad3bc-90de-4504-8ac0-848188caa2a9"),
        new("1d3e9d0b-05b4-4c5a-84a6-534a380ba671"),
        new("96643109-75ec-471b-8962-006cc79e6c15"),
        new("26e50873-79ce-4511-812c-2a152bfedbf1"),
        new("1cab44f6-99d4-4866-bbcc-5e35bcef63a5"),
        new("6af3c1b6-1c38-47a4-bfac-8c08d3d10083"),
        new("f4511dd4-b057-44a4-84f1-cb2e0be24048"),
        new("bca29bc5-67e8-4665-a082-f887016b77e2"),
        new("7f2783b5-b46a-45e5-8e95-02346057c83f"),
        new("8bc75c39-6236-4c4a-b12a-29da54baecc7"),
        new("ad2850a0-6051-4c61-8368-801028906547"),
    };

    private static readonly Dictionary<Guid, string> BestiaryDescriptions = new()
    {
        [new("ef31d056-1c2a-5902-adfb-e21b10628c48")] = "Entre la sal y los viejos tablones, su armadura guarda el brillo frío de la marea.",
        [new("890aecaa-8891-5f22-b262-75011e30446d")] = "Aprendió a beber de los charcos de roca y a esconderse en cuanto cambia la marea.",
        [new("d4ecfc91-635d-53d1-8648-b1dbef78989d")] = "El ruido que devuelve la cueva no siempre viene de la pared: este murciélago vigila desde arriba.",
        [new("f6a23e5f-1124-5898-a35c-234af2aaf5d3")] = "La sombra espera inmóvil junto a la luz que antaño cuidaba. En la costa prefieren no decir por qué.",
        [new("76df2134-02a6-529a-ac43-5fc517ebf99d")] = "Las caravanas aprendieron a esconder sus faroles cuando este vigía ronda entre las dunas.",
        [new("910ea571-97fb-5e80-808d-2fb689949bbd")] = "Deja un rastro quebrado en la arena húmeda del acueducto.",
        [new("c01bd068-87c6-5d95-8021-6395538e3e34")] = "Custodia la cámara desde que el último guardaválvulas abandonó Milva.",
        [new("07661b3f-3057-4c95-8271-172dea57748d")] = "Bajo la capucha, dos luces se asoman donde debería haber un rostro.",
        [new("5145d225-11c9-4bcd-a11e-e5552429f132")] = "Una gota violeta con más carácter del que su tamaño sugiere.",
        [new("342b2bb5-e243-48ef-a0fa-7a18c5c2b382")] = "Tiene poco cuerpo para tanta determinación gelatinosa.",
        [new("c1e2b6bc-afae-4511-b1c8-fa9e89e785fc")] = "Su abdomen encendido parece una brasa atrapada entre ocho patas.",
        [new("a5363988-387a-4fad-ad68-7ec9a35a07d3")] = "Pequeñas como un apunte al margen, imposibles de confundir con tinta.",
        [new("18bf6138-219c-4761-85fd-4fcad3be075c")] = "Su figura verde parece tallada para una vieja fábula del bosque.",
        [new("f25a2986-43f0-4a63-9a80-9781f7254946")] = "Una silueta verde que no necesita huesos para sostenerse.",
        [new("6420e486-bc96-40c6-a9a6-5ef737ef2efd")] = "El oro de su cuerpo resalta entre dos alas abiertas.",
        [new("14d1f98f-06e8-4180-9844-883353c88eab")] = "En las páginas del Abismo, hasta el zumbido parece de otro color.",
        [new("41acc6a4-b6bd-4bc2-b44c-cebc468fd264")] = "La luz del abdomen dibuja su contorno sobre un cuerpo oscuro.",
        [new("28392053-4a48-48b2-bc55-b8ad8f6e1463")] = "Un par de orejas claras bastan para reconocer esta pequeña silueta.",
        [new("7e957b0e-af9b-4747-abf2-090b11b91040")] = "De lejos podría pasar por un copo, hasta que se distinguen las orejas.",
        [new("2d5058cb-2b9e-4531-918f-fabd742c0d27")] = "Su perfil redondo parece cambiar con cada ondulación.",
        [new("21b24eae-5885-4122-a49c-7d13bc8f0ba5")] = "Su cuerpo enrollado queda como una firma dibujada en el suelo.",
        [new("64f1b900-7606-4ceb-a8d1-d35d63ea872c")] = "La cabeza erguida rompe la curva dorada de sus anillos.",
        [new("8221494c-4c1a-46b2-96c3-5bcc7df3ea47")] = "Una figura robusta bajo un casco que deja ver muy poco del rostro.",
        [new("0f7dc82e-0b45-448c-a74d-d0e6d3a90cd7")] = "La armadura conserva la silueta orca, marcada con los tonos del Abismo.",
        [new("f4ac9645-81f3-4a3e-81fd-91df800ba877")] = "Las puntas de su armadura enmarcan un rostro casi oculto.",
        [new("7bc5f6f0-309f-4f01-94cf-e11319fc9f0d")] = "Los colmillos claros contrastan con el pelaje cobrizo.",
        [new("eeb51acc-b77d-4a6c-920a-6ae5f59806a2")] = "El sombrero inclinado apenas deja ver sus ojos brillantes.",
        [new("b4ec79fc-c691-4cc2-9072-fc82c33d6759")] = "Las alas abiertas son más anchas que su figura oscura.",
        [new("25936e52-0a91-4e9a-b205-61d35314296b")] = "La calavera y las costillas dibujan un contorno imposible de confundir.",
        [new("78c87c55-c9d1-4945-9394-7e4111b0d508")] = "Las patas de Aracni parecen demasiado largas incluso para su gran cuerpo.",
        [new("b68df75c-3671-40d9-8e93-71a1fa9beb7a")] = "Una corona convierte a esta enorme forma gelatinosa en toda una figura regia.",
        [new("c6a24833-f72b-4c6e-acca-b2ac40d38a77")] = "Su figura encendida parece recortada de una ilustración infernal.",
        [new("502a8026-0266-4865-afeb-912c3f8f4172")] = "Su ancha cabeza verde domina una figura de hombros bajos.",
        [new("08cd8612-4fa4-440c-bcd8-531ca2a44e4e")] = "Tiene el color de un cartel de advertencia y la forma de una sombrilla.",
        [new("36013028-332e-4e8e-bc17-db716faa6858")] = "La cobertura oscura de su cabeza contrasta con el blanco de los huesos.",
        [new("7e72a769-9475-4c46-a4c8-86b2444e871f")] = "Los azules claros de su cuerpo recuerdan al hielo visto a contraluz.",
        [new("678e7dec-5b8b-4b8f-89fb-023c574d6d20")] = "Su forma es baja, inquieta y casi enteramente líquida.",
        [new("10bf4482-56e3-42d8-9e8e-4484bfd4dc52")] = "Su armadura roja tiene el aire de un dragón tallado en metal.",
        [new("7fd3485b-e644-4a6d-b529-41d70551669c")] = "La máscara pálida sobresale de un cuerpo que casi se pierde en la sombra.",
        [new("c2006b1e-86f5-4ef0-9662-6070195375d0")] = "Su atuendo oscuro enmarca la calavera como un retrato antiguo.",
        [new("a6644d9c-d494-405c-8ee8-a303283c4a86")] = "El equipo azul rompe el verde de su figura y deja una silueta inconfundible.",
        [new("85e9c5a7-afda-4333-bd52-ab4e7cdc9e89")] = "Su protección oscura enmarca una cara verde de gesto severo.",
        [new("9599886b-4fe2-4cdf-828e-cab4a9c7ed01")] = "Los detalles rojos de su equipo resaltan sobre la piel verde.",
        [new("08448c9e-ad9a-406b-b6c8-63d70fc462b7")] = "Su silueta redonda parece un sello gelatinoso del Abismo.",
        [new("b93ad3bc-90de-4504-8ac0-848188caa2a9")] = "Entre sus reflejos, el tinte rojo marca esta variante gelatinosa.",
        [new("1d3e9d0b-05b4-4c5a-84a6-534a380ba671")] = "Los brazos anchos y el cuerpo pesado dejan poco espacio al detalle fino.",
        [new("96643109-75ec-471b-8962-006cc79e6c15")] = "El blanco y el azul de sus huesos hacen que parezca tallado en escarcha.",
        [new("26e50873-79ce-4511-812c-2a152bfedbf1")] = "Un rostro rojo aparece entre las puntas de una armadura imponente.",
        [new("1cab44f6-99d4-4866-bbcc-5e35bcef63a5")] = "Su gran cabeza y sus salientes cobran el color del Abismo.",
        [new("6af3c1b6-1c38-47a4-bfac-8c08d3d10083")] = "Las formas que rodean la cabeza de Camri parecen bocetos de ojos.",
        [new("f4511dd4-b057-44a4-84f1-cb2e0be24048")] = "El rostro rojizo resalta en la sombra de su atuendo de mago.",
        [new("bca29bc5-67e8-4665-a082-f887016b77e2")] = "Su cuerpo compacto guarda reflejos claros bajo una cresta fina.",
        [new("7f2783b5-b46a-45e5-8e95-02346057c83f")] = "La forma gelatinosa apenas se adivina entre tantos pliegues irregulares.",
        [new("8bc75c39-6236-4c4a-b12a-29da54baecc7")] = "Entre sus hojas destaca una mandíbula que nadie confundiría con una flor.",
        [new("ad2850a0-6051-4c61-8368-801028906547")] = "Las piezas oscuras de su equipo subrayan su figura pesada.",
        [new("95782299-be01-5c13-bd4e-fb6756af735f")] = "La cola arqueada y las pinzas dibujan su silueta sobre la arena.",
        [new("59b0b126-93a0-507f-9643-ef50c324a095")] = "El sombrero moteado es lo primero que asoma entre la hierba.",
        [new("4ba2f343-d1f0-5b37-bbb9-a515ec1d8808")] = "Las astas se recortan como ramas sobre su pelaje oscuro.",
        [new("dc0b9281-eb5d-5bcb-9336-fbda4f3eaced")] = "Una masa brillante que nunca conserva del todo su forma.",
        [new("c9283c83-6a6d-5693-8f2c-9efebe614816")] = "Bajo el gorro rojo, la barba blanca enmarca un gesto poco festivo.",
    };

    private sealed record MobileBestiaryEntry(Guid Id, string? Name, int Level, string[] Loot, bool Discovered);
    private static Player? _bestiaryOwner;
    private static HashSet<Guid> _bestiaryDiscovered = new();
    private static global::Android.App.AlertDialog? _bestiaryDialog;
    private static volatile bool _bestiaryVisible;
    private static Action<MobileBestiaryEntry[], bool>? _bestiaryPaint;

    internal static bool KabraReceiveBestiary(ChatMsgPacket packet)
    {
        if (packet.Type != ChatMessageType.Notice ||
            packet.Target?.StartsWith(BestiaryTarget, StringComparison.Ordinal) != true ||
            packet.Message?.StartsWith(BestiaryHeader, StringComparison.Ordinal) != true) return false;
        if (!Guid.TryParseExact(packet.Target.AsSpan(BestiaryTarget.Length), "N", out var owner) ||
            Globals.Me is not { IsDisposed: false } player || player.Id != owner) return true;
        var list = packet.Message.AsSpan(BestiaryHeader.Length);
        if (list.Length > 8447 || (list.Length != 0 && (list.Length + 1) % 33 != 0)) return true;
        var ids = new HashSet<Guid>();
        for (int i = 0; i < list.Length; i += 33)
            if ((i > 0 && list[i - 1] != ',') ||
                !Guid.TryParseExact(list.Slice(i, 32), "N", out var creature) ||
                creature == Guid.Empty || !ids.Add(creature)) return true;
        GameInputQueue.Enqueue(() =>
        {
            if (!ReferenceEquals(Globals.Me, player)) return;
            _bestiaryOwner = player;
            _bestiaryDiscovered = ids;
            var activity = _nativeActivity;
            if (!_bestiaryVisible || activity == null) return;
            var snapshot = CaptureBestiary(true);
            activity.RunOnUiThread(() => _bestiaryPaint?.Invoke(snapshot, true));
        });
        return true;
    }

    private static MobileBestiaryEntry[] CaptureBestiary(bool ready)
    {
        var known = ready ? _bestiaryDiscovered : new HashSet<Guid>();
        return BestiaryCatalog.Concat(known.Except(BestiaryCatalog).Order()).Select(id =>
        {
            var discovered = known.Contains(id);
            var npc = discovered ? NpcBase.Get(id) : null;
            var loot = npc?.Drops?.Select(drop => ItemBase.Get(drop.ItemId)?.Name)
                .OfType<string>().Distinct().ToArray() ?? Array.Empty<string>();
            return new MobileBestiaryEntry(id, npc?.Name, npc?.Level ?? 0, loot, discovered);
        }).ToArray();
    }

    private static void KabraOpenBestiary()
    {
        GameInputQueue.Enqueue(() =>
        {
            var activity = _nativeActivity;
            if (activity == null || Globals.Me is not { IsDisposed: false }) return;
            var ready = ReferenceEquals(_bestiaryOwner, Globals.Me);
            var snapshot = CaptureBestiary(ready);
            activity.RunOnUiThread(() => ShowMobileBestiary(activity, snapshot, ready));
        });
    }

    private static void ShowMobileBestiary(AndroidGameActivity activity, MobileBestiaryEntry[] snapshot, bool ready)
    {
        _bestiaryDialog?.Dismiss();
        var root = KabraPanel(activity);
        var summary = KabraText(activity, "", 13, true);
        root.AddView(summary);
        var content = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        var metrics = activity.Resources?.DisplayMetrics;
        int height = (int)((metrics?.HeightPixels ?? 900) / (metrics?.Density ?? 1f));
        root.AddView(KabraScroll(activity, content, Math.Clamp(height - 135, 125, 330)));
        var dialog = new global::Android.App.AlertDialog.Builder(activity)
            .SetTitle("Bestiario de Kabra").SetView(root).SetNegativeButton("Cerrar", (_, _) => { }).Create();
        _bestiaryDialog = dialog;
        _bestiaryVisible = true;
        _bestiaryPaint = Paint;
        dialog.DismissEvent += (_, _) =>
        {
            if (!ReferenceEquals(_bestiaryDialog, dialog)) return;
            _bestiaryVisible = false;
            _bestiaryPaint = null;
        };
        dialog.Show();
        Paint(snapshot, ready);

        void Paint(MobileBestiaryEntry[] creatures, bool synced)
        {
            summary.Text = synced ? $"{creatures.Count(c => c.Discovered)} / {creatures.Length} descubiertas" :
                "Esperando el registro del personaje…";
            content.RemoveAllViews();
            foreach (var group in creatures.Chunk(4))
            {
                var row = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
                foreach (var creature in group)
                {
                    var card = new LinearLayout(activity) { Orientation = Orientation.Vertical, Clickable = true };
                    card.Background = NativeBackground(activity, creature.Discovered);
                    var icon = KabraImage(activity, "gui/kabra_v10_portrait_" + creature.Id.ToString("N") + ".png");
                    if (creature.Discovered && icon.Drawable != null)
                        card.AddView(icon, new LinearLayout.LayoutParams(-1, Dp(activity, 48)));
                    var label = KabraText(activity, creature.Name ?? (creature.Discovered ? "Registrada" : "???"), 11);
                    label.Gravity = GravityFlags.Center;
                    card.AddView(label, new LinearLayout.LayoutParams(-1, 0, 1f));
                    card.Click += (_, _) =>
                    {
                        var details = !creature.Discovered ? "Derrotá a esta criatura para revelar su ficha." :
                            string.Join("\n\n", new[]
                            {
                                creature.Level > 0 ? "Nivel " + creature.Level : "Ficha registrada",
                                BestiaryDescriptions.GetValueOrDefault(creature.Id, ""),
                                creature.Loot.Length == 0 ? "" : "Botín: " + string.Join(", ", creature.Loot)
                            }.Where(line => line.Length > 0));
                        new global::Android.App.AlertDialog.Builder(activity)
                            .SetTitle(creature.Name ?? "Criatura").SetMessage(details)
                            .SetPositiveButton("Volver", (_, _) => { }).Show();
                    };
                    row.AddView(card, new LinearLayout.LayoutParams(0, Dp(activity, 82), 1f)
                    { LeftMargin = Dp(activity, 3), RightMargin = Dp(activity, 3), BottomMargin = Dp(activity, 5) });
                }
                content.AddView(row);
            }
        }
    }
}

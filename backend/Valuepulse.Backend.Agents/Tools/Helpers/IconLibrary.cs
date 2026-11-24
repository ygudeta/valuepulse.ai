using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Valuepulse.Backend.Agents.Tools.Helpers
{
    public static class IconLibrary
    {
        private static readonly Random _rng = new Random();
        private static Dictionary<string, string> _hintToIconId;

        // =================================================================================
        // Categories (Matches icons(symbols).js structure)
        // =================================================================================

        public static readonly Dictionary<string, List<string>> Categories =
            new Dictionary<string, List<string>>
            {
                { "Airlines & Aviation", new List<string> { "vp:i-[mdi--airballoon]", "vp:i-[mdi--airplane-landing]", "vp:i-[mdi--airplane]", "vp:i-[mdi--airport]", "vp:i-[mdi--bag-carry-on]", "vp:i-[mdi--bag-checked]", "vp:i-[mdi--bag-personal]", "vp:i-[mdi--drone]", "vp:i-[mdi--helicopter]", "vp:i-[mdi--parachute]", "vp:i-[mdi--passport-biometric]", "vp:i-[mdi--passport]", "vp:i-[mdi--plane-car]", "vp:i-[mdi--plane-train]", "vp:i-[mdi--rocket-launch]", "vp:i-[mdi--rocket]", "vp:i-[mdi--seat-passenger]", "vp:i-[mdi--seat-recline-extra]", "vp:i-[mdi--seatbelt]", "vp:i-[mdi--shield-airplane]" } },
                { "Agriculture & Nature", new List<string> { "vp:i-[mdi--barn]", "vp:i-[mdi--bat]", "vp:i-[mdi--bee]", "vp:i-[mdi--bird]", "vp:i-[mdi--cactus]", "vp:i-[mdi--cat]", "vp:i-[mdi--clover]", "vp:i-[mdi--corn]", "vp:i-[mdi--cow]", "vp:i-[mdi--dog]", "vp:i-[mdi--donkey]", "vp:i-[mdi--duck]", "vp:i-[mdi--earth]", "vp:i-[mdi--flower]", "vp:i-[mdi--forest]", "vp:i-[mdi--grain]", "vp:i-[mdi--grass]", "vp:i-[mdi--horse]", "vp:i-[mdi--island]", "vp:i-[mdi--koala]", "vp:i-[mdi--leaf]", "vp:i-[mdi--nature]", "vp:i-[mdi--owl]", "vp:i-[mdi--panda]", "vp:i-[mdi--paw]", "vp:i-[mdi--pig]", "vp:i-[mdi--rabbit]", "vp:i-[mdi--rodent]", "vp:i-[mdi--seed]", "vp:i-[mdi--shark]", "vp:i-[mdi--sheep]", "vp:i-[mdi--snail]", "vp:i-[mdi--snake]", "vp:i-[mdi--spider]", "vp:i-[mdi--sprout]", "vp:i-[mdi--tree]", "vp:i-[mdi--turkey]", "vp:i-[mdi--turtle]", "vp:i-[mdi--water]", "vp:i-[mdi--waves]", "vp:i-[mdi--weather-hurricane]" } },
                { "Automotive & Transportation", new List<string> { "vp:i-[mdi--airbag]", "vp:i-[mdi--alpha-n]", "vp:i-[mdi--alpha-p]", "vp:i-[mdi--anchor]", "vp:i-[mdi--bicycle]", "vp:i-[mdi--bus]", "vp:i-[mdi--car-esp]", "vp:i-[mdi--car]", "vp:i-[mdi--caravan]", "vp:i-[mdi--engine]", "vp:i-[mdi--ferry]", "vp:i-[mdi--gondola]", "vp:i-[mdi--highway]", "vp:i-[mdi--jeepney]", "vp:i-[mdi--moped]", "vp:i-[mdi--motorway]", "vp:i-[mdi--octagon]", "vp:i-[mdi--road-variant]", "vp:i-[mdi--road]", "vp:i-[mdi--sail-boat]", "vp:i-[mdi--scooter]", "vp:i-[mdi--subway]", "vp:i-[mdi--taxi]", "vp:i-[mdi--tire]", "vp:i-[mdi--tractor]", "vp:i-[mdi--train]", "vp:i-[mdi--tram]", "vp:i-[mdi--truck]", "vp:i-[mdi--tunnel]", "vp:i-[mdi--unicycle]", "vp:i-[mdi--wave]" } },
                { "Banking & Finance", new List<string> { "vp:i-[mdi--account-cash]", "vp:i-[mdi--account-credit-card]", "vp:i-[mdi--bank-circle]", "vp:i-[mdi--bank-transfer-in]", "vp:i-[mdi--bank-transfer-out]", "vp:i-[mdi--bank]", "vp:i-[mdi--bitcoin]", "vp:i-[mdi--cash-multiple]", "vp:i-[mdi--cash]", "vp:i-[mdi--checkbook]", "vp:i-[mdi--circle-multiple]", "vp:i-[mdi--contactless-payment-circle]", "vp:i-[mdi--contactless-payment]", "vp:i-[mdi--credit-card-chip]", "vp:i-[mdi--credit-card-fast]", "vp:i-[mdi--credit-card]", "vp:i-[mdi--currency-bdt]", "vp:i-[mdi--currency-usd]", "vp:i-[mdi--file-sign]", "vp:i-[mdi--finance]", "vp:i-[mdi--hand-coin]", "vp:i-[mdi--integrated-circuit-chip]", "vp:i-[mdi--invoice-export-outline]", "vp:i-[mdi--invoice-fast]", "vp:i-[mdi--invoice-text-fast]", "vp:i-[mdi--invoice-text-send]", "vp:i-[mdi--invoice]", "vp:i-[mdi--litecoin]", "vp:i-[mdi--network-pos]", "vp:i-[mdi--piggy-bank]", "vp:i-[mdi--receipt-text-send]", "vp:i-[mdi--receipt-text]", "vp:i-[mdi--safe]", "vp:i-[mdi--transfer]", "vp:i-[mdi--trending-down]", "vp:i-[mdi--trending-up]", "vp:i-[mdi--wallet-bifold]", "vp:i-[mdi--wallet]" } },
                { "Construction & Engineering", new List<string> { "vp:i-[mdi--account-hard-hat]", "vp:i-[mdi--axe]", "vp:i-[mdi--bolt]", "vp:i-[mdi--box-cutter]", "vp:i-[mdi--bulldozer]", "vp:i-[mdi--car-wrench]", "vp:i-[mdi--circular-saw]", "vp:i-[mdi--crane]", "vp:i-[mdi--dump-truck]", "vp:i-[mdi--excavator]", "vp:i-[mdi--gantry-crane]", "vp:i-[mdi--hammer-sickle]", "vp:i-[mdi--hammer]", "vp:i-[mdi--hand-saw]", "vp:i-[mdi--hard-hat]", "vp:i-[mdi--ladder]", "vp:i-[mdi--mower-bag-on]", "vp:i-[mdi--nail]", "vp:i-[mdi--nut]", "vp:i-[mdi--pencil-ruler]", "vp:i-[mdi--pickaxe]", "vp:i-[mdi--pier-crane]", "vp:i-[mdi--pipe-wrench]", "vp:i-[mdi--pitchfork]", "vp:i-[mdi--pliers]", "vp:i-[mdi--progress-wrench]", "vp:i-[mdi--rake]", "vp:i-[mdi--razor-double-edge]", "vp:i-[mdi--rivet]", "vp:i-[mdi--robot-mower-outline]", "vp:i-[mdi--ruler-square]", "vp:i-[mdi--saw-blade]", "vp:i-[mdi--screw-flat-top]", "vp:i-[mdi--screw-lag]", "vp:i-[mdi--screw-round-top]", "vp:i-[mdi--screwdriver]", "vp:i-[mdi--set-square]", "vp:i-[mdi--shovel]", "vp:i-[mdi--sickle]", "vp:i-[mdi--spade]", "vp:i-[mdi--spirit-level]", "vp:i-[mdi--tape-measure]", "vp:i-[mdi--toolbox]", "vp:i-[mdi--tools]", "vp:i-[mdi--wheel-barrow]", "vp:i-[mdi--wrench]" } },
                { "Education & Science", new List<string> { "vp:i-[mdi--atom-variant]", "vp:i-[mdi--atom]", "vp:i-[mdi--aurora]", "vp:i-[mdi--beaker]", "vp:i-[mdi--binoculars]", "vp:i-[mdi--book-open]", "vp:i-[mdi--book]", "vp:i-[mdi--bookshelf]", "vp:i-[mdi--bottle-tonic]", "vp:i-[mdi--bus-school]", "vp:i-[mdi--certificate]", "vp:i-[mdi--chair-school]", "vp:i-[mdi--flask-empty]", "vp:i-[mdi--flask]", "vp:i-[mdi--fountain-pen]", "vp:i-[mdi--lead-pencil]", "vp:i-[mdi--library]", "vp:i-[mdi--magnet]", "vp:i-[mdi--math-compass]", "vp:i-[mdi--microscope]", "vp:i-[mdi--molecule-co2]", "vp:i-[mdi--molecule]", "vp:i-[mdi--orbit]", "vp:i-[mdi--periodic-table]", "vp:i-[mdi--podium-gold]", "vp:i-[mdi--presentation]", "vp:i-[mdi--projector]", "vp:i-[mdi--radioactive-circle]", "vp:i-[mdi--radioactive]", "vp:i-[mdi--school]", "vp:i-[mdi--telescope]", "vp:i-[mdi--test-tube-empty]", "vp:i-[mdi--test-tube]", "vp:i-[mdi--trophy-award]" } },
                { "Energy & Utilities", new List<string> { "vp:i-[mdi--battery-alert-bluetooth]", "vp:i-[mdi--battery-alert-variant-outline]", "vp:i-[mdi--battery-bluetooth-variant]", "vp:i-[mdi--battery-charging-high]", "vp:i-[mdi--battery-charging-medium]", "vp:i-[mdi--battery-low]", "vp:i-[mdi--battery-unknown-bluetooth]", "vp:i-[mdi--battery]", "vp:i-[mdi--current-ac]", "vp:i-[mdi--current-dc]", "vp:i-[mdi--ev-station]", "vp:i-[mdi--fuel-cell]", "vp:i-[mdi--fuel]", "vp:i-[mdi--gas-cylinder]", "vp:i-[mdi--generator-mobile]", "vp:i-[mdi--generator-portable]", "vp:i-[mdi--heat-pump]", "vp:i-[mdi--home-battery]", "vp:i-[mdi--home-lightning-bolt]", "vp:i-[mdi--hvac]", "vp:i-[mdi--hydrogen-station]", "vp:i-[mdi--lightning-bolt]", "vp:i-[mdi--meter-electric]", "vp:i-[mdi--microsoft-xbox-controller-battery-empty]", "vp:i-[mdi--microsoft-xbox-controller-battery-medium]", "vp:i-[mdi--oil-lamp]", "vp:i-[mdi--oil]", "vp:i-[mdi--power-cycle]", "vp:i-[mdi--power-plug-battery]", "vp:i-[mdi--power-plug]", "vp:i-[mdi--radiator]", "vp:i-[mdi--solar-panel]", "vp:i-[mdi--solar-power]", "vp:i-[mdi--thermostat]", "vp:i-[mdi--transmission-tower]", "vp:i-[mdi--turbine]", "vp:i-[mdi--water-pump]", "vp:i-[mdi--water-well]", "vp:i-[mdi--wind-power]", "vp:i-[mdi--wind-turbine]" } },
                { "Food & Hospitality", new List<string> { "vp:i-[mdi--baguette]", "vp:i-[mdi--barley]", "vp:i-[mdi--beer]", "vp:i-[mdi--bowl]", "vp:i-[mdi--cake]", "vp:i-[mdi--candy]", "vp:i-[mdi--carrot]", "vp:i-[mdi--cheese]", "vp:i-[mdi--coffee-outline]", "vp:i-[mdi--coffee]", "vp:i-[mdi--cookie]", "vp:i-[mdi--corn]", "vp:i-[mdi--cup-water]", "vp:i-[mdi--cup]", "vp:i-[mdi--egg]", "vp:i-[mdi--fish]", "vp:i-[mdi--food]", "vp:i-[mdi--fridge]", "vp:i-[mdi--fruit-cherries]", "vp:i-[mdi--grill]", "vp:i-[mdi--hops]", "vp:i-[mdi--keg]", "vp:i-[mdi--kettle]", "vp:i-[mdi--leaf]", "vp:i-[mdi--leek]", "vp:i-[mdi--liquor]", "vp:i-[mdi--muffin]", "vp:i-[mdi--pasta]", "vp:i-[mdi--peanut]", "vp:i-[mdi--pizza]", "vp:i-[mdi--pot]", "vp:i-[mdi--pretzel]", "vp:i-[mdi--rice]", "vp:i-[mdi--sausage]", "vp:i-[mdi--scale]", "vp:i-[mdi--shaker]", "vp:i-[mdi--silverware-fork-knife]", "vp:i-[mdi--spa]", "vp:i-[mdi--stove]", "vp:i-[mdi--taco]", "vp:i-[mdi--tea]", "vp:i-[mdi--toaster]", "vp:i-[mdi--water]" } },
                { "Government & Legal", new List<string> { "vp:i-[mdi--ballot]", "vp:i-[mdi--book-cross]", "vp:i-[mdi--church]", "vp:i-[mdi--cross-celtic]", "vp:i-[mdi--cross]", "vp:i-[mdi--crown]", "vp:i-[mdi--dharmachakra]", "vp:i-[mdi--email-seal]", "vp:i-[mdi--fire-station]", "vp:i-[mdi--fire-truck]", "vp:i-[mdi--flag]", "vp:i-[mdi--gavel]", "vp:i-[mdi--handshake-outline]", "vp:i-[mdi--home-city]", "vp:i-[mdi--home-group]", "vp:i-[mdi--justice]", "vp:i-[mdi--khanda]", "vp:i-[mdi--mosque]", "vp:i-[mdi--om]", "vp:i-[mdi--pillar]", "vp:i-[mdi--police-badge]", "vp:i-[mdi--scale-balance]", "vp:i-[mdi--seal]", "vp:i-[mdi--shield-cross]", "vp:i-[mdi--shield-home]", "vp:i-[mdi--star-crescent]", "vp:i-[mdi--synagogue]", "vp:i-[mdi--temple-buddhist]", "vp:i-[mdi--temple-hindu]", "vp:i-[mdi--vote]" } },
                { "Healthcare & Medical", new List<string> { "vp:i-[mdi--allergy]", "vp:i-[mdi--ambulance]", "vp:i-[mdi--baby-face]", "vp:i-[mdi--baby]", "vp:i-[mdi--bacteria-outline]", "vp:i-[mdi--bacteria]", "vp:i-[mdi--bandage]", "vp:i-[mdi--biohazard]", "vp:i-[mdi--blood-bag]", "vp:i-[mdi--bone]", "vp:i-[mdi--brain]", "vp:i-[mdi--cannabis]", "vp:i-[mdi--clipboard-pulse]", "vp:i-[mdi--diabetes]", "vp:i-[mdi--dna]", "vp:i-[mdi--doctor]", "vp:i-[mdi--ear-hearing]", "vp:i-[mdi--face-mask]", "vp:i-[mdi--hand-wash]", "vp:i-[mdi--hand-water]", "vp:i-[mdi--heart-pulse]", "vp:i-[mdi--hospital-box]", "vp:i-[mdi--hospital-building]", "vp:i-[mdi--hospital]", "vp:i-[mdi--human-cane]", "vp:i-[mdi--human-male-female]", "vp:i-[mdi--human-male]", "vp:i-[mdi--iv-bag]", "vp:i-[mdi--lungs]", "vp:i-[mdi--medical-bag]", "vp:i-[mdi--medication]", "vp:i-[mdi--meditation]", "vp:i-[mdi--minus-circle]", "vp:i-[mdi--mother-nurse]", "vp:i-[mdi--needle]", "vp:i-[mdi--pill-multiple]", "vp:i-[mdi--pill]", "vp:i-[mdi--prescription]", "vp:i-[mdi--pulse]", "vp:i-[mdi--radiology-box]", "vp:i-[mdi--reproduction]", "vp:i-[mdi--stethoscope]", "vp:i-[mdi--stomach]", "vp:i-[mdi--tooth-outline]", "vp:i-[mdi--tooth]", "vp:i-[mdi--toothbrush]", "vp:i-[mdi--virus]", "vp:i-[mdi--wheelchair]" } },
                { "Manufacturing & Industrial", new List<string> { "vp:i-[mdi--cog]", "vp:i-[mdi--cogs]", "vp:i-[mdi--factory]", "vp:i-[mdi--fridge-industrial]", "vp:i-[mdi--gauge]", "vp:i-[mdi--hydraulic-oil-level]", "vp:i-[mdi--laser-pointer]", "vp:i-[mdi--piston]", "vp:i-[mdi--printer-3d-nozzle]", "vp:i-[mdi--printer-3d]", "vp:i-[mdi--quality-high]", "vp:i-[mdi--quality-low]", "vp:i-[mdi--robot-industrial]", "vp:i-[mdi--robot]", "vp:i-[mdi--silo]", "vp:i-[mdi--warehouse]" } },
                { "Media & Entertainment", new List<string> { "vp:i-[mdi--album]", "vp:i-[mdi--atv]", "vp:i-[mdi--bike]", "vp:i-[mdi--bugle]", "vp:i-[mdi--cards]", "vp:i-[mdi--disc]", "vp:i-[mdi--film]", "vp:i-[mdi--ghost]", "vp:i-[mdi--gog]", "vp:i-[mdi--golf]", "vp:i-[mdi--kite]", "vp:i-[mdi--mace]", "vp:i-[mdi--medal]", "vp:i-[mdi--midi]", "vp:i-[mdi--movie]", "vp:i-[mdi--music]", "vp:i-[mdi--piano]", "vp:i-[mdi--podium]", "vp:i-[mdi--polo]", "vp:i-[mdi--puzzle]", "vp:i-[mdi--radio]", "vp:i-[mdi--rowing]", "vp:i-[mdi--rugby]", "vp:i-[mdi--run-fast]", "vp:i-[mdi--run]", "vp:i-[mdi--skate]", "vp:i-[mdi--ski]", "vp:i-[mdi--soccer]", "vp:i-[mdi--spear]", "vp:i-[mdi--swim]", "vp:i-[mdi--tennis]", "vp:i-[mdi--ticket-confirmation]", "vp:i-[mdi--ticket]", "vp:i-[mdi--torch]", "vp:i-[mdi--trophy]", "vp:i-[mdi--vhs]", "vp:i-[mdi--video]", "vp:i-[mdi--violin]", "vp:i-[mdi--walk]", "vp:i-[mdi--yoga]" } },
                { "Real Estate & Home", new List<string> { "vp:i-[mdi--beach]", "vp:i-[mdi--bed]", "vp:i-[mdi--blender]", "vp:i-[mdi--broom]", "vp:i-[mdi--city]", "vp:i-[mdi--desk]", "vp:i-[mdi--domain]", "vp:i-[mdi--door]", "vp:i-[mdi--fan]", "vp:i-[mdi--fence]", "vp:i-[mdi--fire]", "vp:i-[mdi--gate]", "vp:i-[mdi--home]", "vp:i-[mdi--iron]", "vp:i-[mdi--kettle]", "vp:i-[mdi--lamp]", "vp:i-[mdi--led-on]", "vp:i-[mdi--lightbulb-on]", "vp:i-[mdi--lightbulb]", "vp:i-[mdi--map-marker-radius]", "vp:i-[mdi--map-marker]", "vp:i-[mdi--mirror]", "vp:i-[mdi--office-building]", "vp:i-[mdi--pier]", "vp:i-[mdi--pipe]", "vp:i-[mdi--pool]", "vp:i-[mdi--power-plug]", "vp:i-[mdi--rug]", "vp:i-[mdi--seat]", "vp:i-[mdi--shower]", "vp:i-[mdi--sofa]", "vp:i-[mdi--stairs]", "vp:i-[mdi--stove]", "vp:i-[mdi--tent]", "vp:i-[mdi--toilet]", "vp:i-[mdi--vacuum]", "vp:i-[mdi--valve]", "vp:i-[mdi--window]", "vp:i-[mdi--z-wave]", "vp:i-[mdi--zigbee]" } },
                { "Retail & Shopping", new List<string> { "vp:i-[mdi--barcode]", "vp:i-[mdi--basket-unfill]", "vp:i-[mdi--basket]", "vp:i-[mdi--bow-tie]", "vp:i-[mdi--cart-percent]", "vp:i-[mdi--cart-plus]", "vp:i-[mdi--cart]", "vp:i-[mdi--cash-register]", "vp:i-[mdi--coat-rack]", "vp:i-[mdi--diaper-outline]", "vp:i-[mdi--dresser]", "vp:i-[mdi--gift]", "vp:i-[mdi--glasses]", "vp:i-[mdi--hanger]", "vp:i-[mdi--hat-fedora]", "vp:i-[mdi--invoice-list]", "vp:i-[mdi--label]", "vp:i-[mdi--lingerie]", "vp:i-[mdi--necklace]", "vp:i-[mdi--package-up]", "vp:i-[mdi--package-variant]", "vp:i-[mdi--package]", "vp:i-[mdi--percent-box]", "vp:i-[mdi--purse]", "vp:i-[mdi--qrcode]", "vp:i-[mdi--receipt]", "vp:i-[mdi--ring]", "vp:i-[mdi--sale]", "vp:i-[mdi--shoe-ballet]", "vp:i-[mdi--shoe-heel]", "vp:i-[mdi--shopping-cart]", "vp:i-[mdi--shopping-music]", "vp:i-[mdi--shopping]", "vp:i-[mdi--store-24-hour]", "vp:i-[mdi--store]", "vp:i-[mdi--storefront]", "vp:i-[mdi--sunglasses]", "vp:i-[mdi--tag]", "vp:i-[mdi--tie]", "vp:i-[mdi--tshirt-crew]", "vp:i-[mdi--tshirt-v]", "vp:i-[mdi--underwear-outline]", "vp:i-[mdi--wallet-giftcard]", "vp:i-[mdi--watch]" } },
                { "Supply Chain & Logistics", new List<string> { "vp:i-[mdi--bicycle-cargo]", "vp:i-[mdi--clipboard-flow]", "vp:i-[mdi--cube-send]", "vp:i-[mdi--dolly]", "vp:i-[mdi--forklift]", "vp:i-[mdi--hand-truck]", "vp:i-[mdi--human-dolly]", "vp:i-[mdi--map-marker-path]", "vp:i-[mdi--package-variant-closed]", "vp:i-[mdi--routes]", "vp:i-[mdi--shipping-pallet]", "vp:i-[mdi--timeline]", "vp:i-[mdi--train-car-container]", "vp:i-[mdi--truck-cargo-container]", "vp:i-[mdi--truck-delivery]", "vp:i-[mdi--truck]", "vp:i-[mdi--warehouse]" } },
                { "Technology & Software", new List<string> { "vp:i-[mdi--angular]", "vp:i-[mdi--api]", "vp:i-[mdi--bash]", "vp:i-[mdi--brain-freeze-outline]", "vp:i-[mdi--chip]", "vp:i-[mdi--cloud]", "vp:i-[mdi--code]", "vp:i-[mdi--codepen]", "vp:i-[mdi--console]", "vp:i-[mdi--database]", "vp:i-[mdi--devices]", "vp:i-[mdi--docker]", "vp:i-[mdi--download]", "vp:i-[mdi--function]", "vp:i-[mdi--git]", "vp:i-[mdi--github]", "vp:i-[mdi--gitlab]", "vp:i-[mdi--harddisk]", "vp:i-[mdi--headset]", "vp:i-[mdi--keyboard]", "vp:i-[mdi--lambda]", "vp:i-[mdi--laptop]", "vp:i-[mdi--memory]", "vp:i-[mdi--monitor]", "vp:i-[mdi--nas]", "vp:i-[mdi--nodejs]", "vp:i-[mdi--react]", "vp:i-[mdi--refresh]", "vp:i-[mdi--regex]", "vp:i-[mdi--server]", "vp:i-[mdi--set-left]", "vp:i-[mdi--set-none]", "vp:i-[mdi--sparkles]", "vp:i-[mdi--sync]", "vp:i-[mdi--tablet]", "vp:i-[mdi--terminal]", "vp:i-[mdi--update]", "vp:i-[mdi--upload]", "vp:i-[mdi--usb]", "vp:i-[mdi--variable]", "vp:i-[mdi--vuejs]", "vp:i-[mdi--wall-fire]", "vp:i-[mdi--web]", "vp:i-[mdi--webcam]", "vp:i-[mdi--webhook]", "vp:i-[mdi--world-wide-web]", "vp:i-[mdi--xml]" } },
                { "Telecom & Networking", new List<string> { "vp:i-[mdi--antenna]", "vp:i-[mdi--bluetooth]", "vp:i-[mdi--cable-data]", "vp:i-[mdi--call-made]", "vp:i-[mdi--call-merge]", "vp:i-[mdi--cellphone-arrow-down-variant]", "vp:i-[mdi--cellphone-link]", "vp:i-[mdi--cellphone]", "vp:i-[mdi--deskphone]", "vp:i-[mdi--dialpad]", "vp:i-[mdi--ethernet]", "vp:i-[mdi--file-phone-outline]", "vp:i-[mdi--headphones]", "vp:i-[mdi--lan-connect]", "vp:i-[mdi--lan]", "vp:i-[mdi--microphone]", "vp:i-[mdi--monitor-cellphone]", "vp:i-[mdi--network-strength-1]", "vp:i-[mdi--network-strength-2]", "vp:i-[mdi--network]", "vp:i-[mdi--nfc]", "vp:i-[mdi--phone-in-talk]", "vp:i-[mdi--phone-incoming-outgoing]", "vp:i-[mdi--phone-ring]", "vp:i-[mdi--phone-rotate-landscape]", "vp:i-[mdi--phone-rotate-portrait]", "vp:i-[mdi--phone]", "vp:i-[mdi--radio-tower]", "vp:i-[mdi--router]", "vp:i-[mdi--satellite]", "vp:i-[mdi--signal-cellular-1]", "vp:i-[mdi--signal-cellular-2]", "vp:i-[mdi--signal]", "vp:i-[mdi--sim]", "vp:i-[mdi--tablet-cellphone]", "vp:i-[mdi--tooltip-cellphone]", "vp:i-[mdi--transmission-tower]", "vp:i-[mdi--voicemail]", "vp:i-[mdi--volume-high]", "vp:i-[mdi--volume-mute]", "vp:i-[mdi--wan]", "vp:i-[mdi--wifi]" } },
                { "Security & Cybersecurity", new List<string> { "vp:i-[mdi--account-lock]", "vp:i-[mdi--alarm]", "vp:i-[mdi--alert-octagon]", "vp:i-[mdi--alert]", "vp:i-[mdi--bug]", "vp:i-[mdi--cctv]", "vp:i-[mdi--crosshairs]", "vp:i-[mdi--exit-run]", "vp:i-[mdi--fingerprint]", "vp:i-[mdi--incognito]", "vp:i-[mdi--key-link]", "vp:i-[mdi--key]", "vp:i-[mdi--lock-open-variant]", "vp:i-[mdi--lock-open]", "vp:i-[mdi--lock]", "vp:i-[mdi--locker]", "vp:i-[mdi--safety-goggles]", "vp:i-[mdi--security]", "vp:i-[mdi--shield-account]", "vp:i-[mdi--shield-alert]", "vp:i-[mdi--shield-bug]", "vp:i-[mdi--shield-check]", "vp:i-[mdi--shield-lock]", "vp:i-[mdi--shield-search]", "vp:i-[mdi--skull]", "vp:i-[mdi--sword-cross]", "vp:i-[mdi--sword]", "vp:i-[mdi--target-account]", "vp:i-[mdi--target]", "vp:i-[mdi--treasure-chest]", "vp:i-[mdi--virus]", "vp:i-[mdi--vpn]" } },
                { "Business & Office", new List<string> { "vp:i-[mdi--account-box]", "vp:i-[mdi--account-clock]", "vp:i-[mdi--account-cog]", "vp:i-[mdi--account-group]", "vp:i-[mdi--account-heart]", "vp:i-[mdi--account-multiple-success]", "vp:i-[mdi--account-tie-hat]", "vp:i-[mdi--account-tie-woman]", "vp:i-[mdi--account-tie]", "vp:i-[mdi--account]", "vp:i-[mdi--archive]", "vp:i-[mdi--attachment]", "vp:i-[mdi--baby-buggy]", "vp:i-[mdi--bookmark]", "vp:i-[mdi--briefcase-account-outline]", "vp:i-[mdi--briefcase]", "vp:i-[mdi--calendar-check]", "vp:i-[mdi--calendar]", "vp:i-[mdi--check-circle]", "vp:i-[mdi--check-decagram]", "vp:i-[mdi--clipboard-check]", "vp:i-[mdi--clipboard-list]", "vp:i-[mdi--clipboard-text]", "vp:i-[mdi--clock]", "vp:i-[mdi--copyright]", "vp:i-[mdi--dance-pole]", "vp:i-[mdi--face-man]", "vp:i-[mdi--face-woman]", "vp:i-[mdi--family-tree]", "vp:i-[mdi--fax]", "vp:i-[mdi--file-certificate]", "vp:i-[mdi--file-document]", "vp:i-[mdi--file-lock]", "vp:i-[mdi--file-outline]", "vp:i-[mdi--folder-lock]", "vp:i-[mdi--folder]", "vp:i-[mdi--handshake]", "vp:i-[mdi--history]", "vp:i-[mdi--horse-human]", "vp:i-[mdi--id-card]", "vp:i-[mdi--login]", "vp:i-[mdi--logout]", "vp:i-[mdi--note]", "vp:i-[mdi--notebook]", "vp:i-[mdi--printer]", "vp:i-[mdi--scanner]", "vp:i-[mdi--settings]", "vp:i-[mdi--signature]", "vp:i-[mdi--ski-water]", "vp:i-[mdi--smart-card]", "vp:i-[mdi--stamper]", "vp:i-[mdi--timer]", "vp:i-[mdi--timetable]", "vp:i-[mdi--tray]" } },
                { "Analytics & Visualization", new List<string> { "vp:i-[mdi--abacus]", "vp:i-[mdi--calculator-variant]", "vp:i-[mdi--calculator]", "vp:i-[mdi--chart-bar]", "vp:i-[mdi--chart-bubble]", "vp:i-[mdi--chart-line]", "vp:i-[mdi--chart-pie]", "vp:i-[mdi--chart-timeline-variant]", "vp:i-[mdi--chevron-up]", "vp:i-[mdi--close-box]", "vp:i-[mdi--counter]", "vp:i-[mdi--database]", "vp:i-[mdi--decimal]", "vp:i-[mdi--delta]", "vp:i-[mdi--diameter]", "vp:i-[mdi--division]", "vp:i-[mdi--earth]", "vp:i-[mdi--equal-box]", "vp:i-[mdi--equal]", "vp:i-[mdi--exponent]", "vp:i-[mdi--filter]", "vp:i-[mdi--finance]", "vp:i-[mdi--flowchart-outline]", "vp:i-[mdi--function]", "vp:i-[mdi--gauge-low]", "vp:i-[mdi--gauge]", "vp:i-[mdi--graph]", "vp:i-[mdi--graphql]", "vp:i-[mdi--grid]", "vp:i-[mdi--infinity]", "vp:i-[mdi--less-than]", "vp:i-[mdi--map-marker]", "vp:i-[mdi--map]", "vp:i-[mdi--minus-box]", "vp:i-[mdi--minus]", "vp:i-[mdi--not-equal]", "vp:i-[mdi--numeric]", "vp:i-[mdi--percent]", "vp:i-[mdi--pi-box]", "vp:i-[mdi--pi]", "vp:i-[mdi--plus-box]", "vp:i-[mdi--plus]", "vp:i-[mdi--poll]", "vp:i-[mdi--radar]", "vp:i-[mdi--sigma]", "vp:i-[mdi--sine-wave]", "vp:i-[mdi--sort]", "vp:i-[mdi--table-large]", "vp:i-[mdi--table]", "vp:i-[mdi--texture-box]", "vp:i-[mdi--variable]" } },
                { "Design & Interface", new List<string> { "vp:i-[mdi--apps]", "vp:i-[mdi--arrow-collapse-horizontal]", "vp:i-[mdi--arrow-decision]", "vp:i-[mdi--at]", "vp:i-[mdi--autorenew]", "vp:i-[mdi--brush]", "vp:i-[mdi--cached]", "vp:i-[mdi--check]", "vp:i-[mdi--circle]", "vp:i-[mdi--close]", "vp:i-[mdi--cone]", "vp:i-[mdi--crop]", "vp:i-[mdi--cube]", "vp:i-[mdi--drag]", "vp:i-[mdi--draw]", "vp:i-[mdi--eye]", "vp:i-[mdi--filter]", "vp:i-[mdi--grid]", "vp:i-[mdi--heart]", "vp:i-[mdi--help-circle]", "vp:i-[mdi--link]", "vp:i-[mdi--marker]", "vp:i-[mdi--menu]", "vp:i-[mdi--minus]", "vp:i-[mdi--paper-edit]", "vp:i-[mdi--pen]", "vp:i-[mdi--pencil]", "vp:i-[mdi--plus]", "vp:i-[mdi--redo]", "vp:i-[mdi--reload]", "vp:i-[mdi--rename]", "vp:i-[mdi--repeat]", "vp:i-[mdi--reply]", "vp:i-[mdi--resize]", "vp:i-[mdi--restore]", "vp:i-[mdi--rhombus]", "vp:i-[mdi--ruler]", "vp:i-[mdi--search]", "vp:i-[mdi--shape]", "vp:i-[mdi--shuffle]", "vp:i-[mdi--sort]", "vp:i-[mdi--sphere]", "vp:i-[mdi--spray]", "vp:i-[mdi--square]", "vp:i-[mdi--star]", "vp:i-[mdi--swap-horizontal]", "vp:i-[mdi--tab]", "vp:i-[mdi--tooltip]", "vp:i-[mdi--undo]" } },
                { "Communication & Social", new List<string> { "vp:i-[mdi--alarm-bell]", "vp:i-[mdi--amazon]", "vp:i-[mdi--apple]", "vp:i-[mdi--balloon]", "vp:i-[mdi--bell-ring]", "vp:i-[mdi--bell]", "vp:i-[mdi--broadcast]", "vp:i-[mdi--bullhorn]", "vp:i-[mdi--cake]", "vp:i-[mdi--chat-processing]", "vp:i-[mdi--chat]", "vp:i-[mdi--comment-account]", "vp:i-[mdi--comment-text]", "vp:i-[mdi--discord]", "vp:i-[mdi--email-fast]", "vp:i-[mdi--email]", "vp:i-[mdi--emoticon-cry]", "vp:i-[mdi--emoticon]", "vp:i-[mdi--facebook]", "vp:i-[mdi--forum]", "vp:i-[mdi--google]", "vp:i-[mdi--inbox]", "vp:i-[mdi--instagram]", "vp:i-[mdi--like]", "vp:i-[mdi--linkedin]", "vp:i-[mdi--megaphone]", "vp:i-[mdi--message-badge]", "vp:i-[mdi--message-bulleted]", "vp:i-[mdi--microsoft]", "vp:i-[mdi--party-popper]", "vp:i-[mdi--podcast]", "vp:i-[mdi--public]", "vp:i-[mdi--reddit]", "vp:i-[mdi--rss]", "vp:i-[mdi--send]", "vp:i-[mdi--share]", "vp:i-[mdi--skype]", "vp:i-[mdi--slack]", "vp:i-[mdi--spotify]", "vp:i-[mdi--sticker-emoji]", "vp:i-[mdi--telegram]", "vp:i-[mdi--thumb-down]", "vp:i-[mdi--thumb-up]", "vp:i-[mdi--twitch]", "vp:i-[mdi--twitter]", "vp:i-[mdi--video-call]", "vp:i-[mdi--whatsapp]", "vp:i-[mdi--youtube]" } }
            };

        // =================================================================================
        // IconDefinitions: AI Context (derived from Categories for GetIconsForPrompt)
        // =================================================================================

        private static Dictionary<string, string> _iconDefinitions;

        /// <summary>
        /// Master list of icons with context descriptions for the AI prompt.
        /// Built from Categories: each icon gets "CategoryName, icon-hint".
        /// </summary>
        public static IReadOnlyDictionary<string, string> IconDefinitions =>
            _iconDefinitions ??= BuildIconDefinitions();

        private static Dictionary<string, string> BuildIconDefinitions()
        {
            var dict = new Dictionary<string, string>();
            foreach (var kvp in Categories)
            {
                var categoryName = kvp.Key;
                foreach (var iconId in kvp.Value)
                {
                    var hint = ExtractIconHint(iconId);
                    dict[iconId] = $"{categoryName}, {hint}";
                }
            }
            return dict;
        }

        private static string ExtractIconHint(string iconId)
        {
            if (string.IsNullOrEmpty(iconId)) return "icon";
            var match = System.Text.RegularExpressions.Regex.Match(iconId, @"mdi--([\w-]+)\]");
            return match.Success ? match.Groups[1].Value.Replace("-", " ") : "icon";
        }

        /// <summary>
        /// Generates a formatted string for the AI Prompt.
        /// </summary>
        public static string GetIconsForPrompt()
        {
            var sb = new StringBuilder();
            foreach (var kvp in IconDefinitions)
            {
                sb.AppendLine($"- ID: \"{kvp.Key}\" (Context: {kvp.Value})");
            }
            return sb.ToString();
        }

        /// <summary>
        /// Validates if the icon exists. Returns default if not found.
        /// </summary>
        public static string ValidateOrFallback(string iconId)
        {
            if (string.IsNullOrWhiteSpace(iconId)) return "vp:i-[mdi--table]";

            return IconDefinitions.ContainsKey(iconId)
                ? iconId
                : "vp:i-[mdi--table]";
        }

        public static string GetRandomIconForCategory(string category)
        {
            if (string.IsNullOrEmpty(category) || !Categories.ContainsKey(category))
            {
                var fallbackCategory = Categories.ContainsKey("Analytics & Visualization")
                    ? "Analytics & Visualization"
                    : Categories.Keys.First();
                var fallbackList = Categories[fallbackCategory];
                return fallbackList.Contains("vp:i-[mdi--table]") ? "vp:i-[mdi--table]" : fallbackList[0];
            }

            var icons = Categories[category];
            return icons[_rng.Next(icons.Count)];
        }

        public static string GetCategoryListString()
        {
            return string.Join(", ", Categories.Keys);
        }

        // =================================================================================
        // Compact Prompt & Reverse Lookup (for IconSelectionTool)
        // =================================================================================

        private static IReadOnlyDictionary<string, string> HintToIconId =>
            _hintToIconId ??= BuildHintToIconId();

        private static Dictionary<string, string> BuildHintToIconId()
        {
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kvp in Categories)
            {
                foreach (var iconId in kvp.Value)
                {
                    var match = System.Text.RegularExpressions.Regex.Match(iconId, @"mdi--([\w-]+)\]");
                    if (match.Success)
                    {
                        dict.TryAdd(match.Groups[1].Value, iconId);
                    }
                }
            }
            return dict;
        }

        /// <summary>
        /// Token-efficient icon list grouped by category for LLM prompts.
        /// Returns only the short mdi names (e.g. "cash-multiple") grouped under category headers.
        /// </summary>
        public static string GetCompactIconListForPrompt()
        {
            var sb = new StringBuilder();
            foreach (var kvp in Categories)
            {
                var hints = kvp.Value.Select(iconId =>
                {
                    var match = System.Text.RegularExpressions.Regex.Match(iconId, @"mdi--([\w-]+)\]");
                    return match.Success ? match.Groups[1].Value : null;
                }).Where(h => h != null);

                sb.AppendLine($"[{kvp.Key}]: {string.Join(", ", hints)}");
            }
            return sb.ToString();
        }

        /// <summary>
        /// Resolves a short icon hint (e.g. "cash-multiple") back to the full icon ID
        /// (e.g. "vp:i-[mdi--cash-multiple]"). Returns fallback if not found.
        /// </summary>
        public static string FindIconByHint(string hint)
        {
            if (string.IsNullOrWhiteSpace(hint)) return "vp:i-[mdi--table]";

            var trimmed = hint.Trim();
            if (HintToIconId.TryGetValue(trimmed, out var iconId))
                return iconId;

            return "vp:i-[mdi--table]";
        }
    }
}

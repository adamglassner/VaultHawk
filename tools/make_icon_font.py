"""Builds VaultHawk's icon fonts from Microsoft's Fluent UI System Icons (MIT) and writes the matching C# constants.

Each icon gets a private-use code point; the app refers to icons by name through the Ic class (Models/Ic.cs),
e.g. Text="{x:Static m:Ic.Home}" in XAML or Ic.Home in code.

    python tools/make_icon_font.py <path to fluentui-system-icons/fonts>

Output: src/VaultHawk.Desktop/Assets/Fonts/VaultHawkIcons-{Regular,Filled}.ttf and src/VaultHawk.Desktop/Models/Ic.cs
"""
import json, sys
from fontTools import subset
from fontTools.ttLib import TTFont
from fontTools.ttLib.tables._c_m_a_p import cmap_format_4

# C# name -> Fluent icon name. Code points are assigned in this order from U+E000, so only ever append.
ICONS = [
    ('Home', 'home'),
    ('Add', 'add'),
    ('Check', 'checkmark'),
    ('Dismiss', 'dismiss'),
    ('Info', 'info'),
    ('Warning', 'warning'),
    ('Search', 'search'),
    ('Settings', 'settings'),
    ('Sun', 'weather_sunny'),
    ('Moon', 'weather_moon'),
    ('Cloud', 'cloud'),
    ('Save', 'save'),
    ('Share', 'share'),
    ('Export', 'arrow_export'),
    ('Import', 'arrow_import'),
    ('Download', 'arrow_download'),
    ('Upload', 'arrow_upload'),
    ('Folder', 'folder'),
    ('FolderOpen', 'folder_open'),
    ('FolderAdd', 'folder_add'),
    ('Star', 'star'),
    ('ChevronUp', 'chevron_up'),
    ('ChevronDown', 'chevron_down'),
    ('ChevronLeft', 'chevron_left'),
    ('ChevronRight', 'chevron_right'),
    ('More', 'more_horizontal'),
    ('Copy', 'copy'),
    ('Document', 'document'),
    ('Apps', 'apps'),
    ('Sync', 'arrow_sync'),
    ('Clock', 'clock'),
    ('Calendar', 'calendar_ltr'),
    ('Tag', 'tag'),
    ('Help', 'question_circle'),
    ('Code', 'code'),
    ('Delete', 'delete'),
    ('Eye', 'eye'),
    ('EyeOff', 'eye_off'),
    ('Lock', 'lock_closed'),
    ('Unlock', 'lock_open'),
    ('Link', 'link'),
    ('Filter', 'filter'),
    ('Sort', 'arrow_sort'),
    ('Sparkle', 'sparkle'),
    ('Person', 'person'),
    ('People', 'people'),
    ('Globe', 'globe'),
    ('Pencil', 'edit'),
    ('Options', 'options'),
    ('History', 'history'),
    ('Archive', 'archive'),
    ('Timer', 'timer'),
    ('Key', 'key'),
    ('Keys', 'key_multiple'),
    ('Password', 'password'),
    ('ShieldLock', 'shield_lock'),
    ('ShieldCheck', 'shield_checkmark'),
    ('ShieldError', 'shield_error'),
    ('ShieldKeyhole', 'shield_keyhole'),
    ('LockShield', 'lock_shield'),
    ('Card', 'payment'),
    ('Wallet', 'wallet_credit_card'),
    ('Identity', 'contact_card'),
    ('Note', 'note'),
    ('PersonKey', 'person_key'),
    ('Fingerprint', 'fingerprint'),
    ('KeyReset', 'key_reset'),
    ('Wifi', 'wifi_lock'),
    ('GlobeShield', 'globe_shield'),
    ('Team', 'people_team'),
    ('PeopleLock', 'people_lock'),
    ('Send', 'send'),
    ('SendClock', 'send_clock'),
    ('Certificate', 'certificate'),
    ('Terminal', 'key_command'),
    ('Server', 'server'),
    ('CloudSync', 'cloud_sync'),
    ('Devices', 'phone_laptop'),
    ('WindowShield', 'window_shield'),
    ('Extension', 'puzzle_piece'),
    ('Keyboard', 'keyboard'),
    ('Laptop', 'laptop'),
    ('QrCode', 'qr_code'),
    ('Alert', 'alert'),
    ('PersonHeart', 'person_heart'),
    ('Shuffle', 'arrow_shuffle'),
    ('NumberSymbol', 'number_symbol'),
    ('Bank', 'building_bank'),
    ('Car', 'vehicle_car'),
    ('Briefcase', 'briefcase'),
    ('Mail', 'mail'),
    ('Phone', 'phone'),
    ('Receipt', 'receipt'),
    ('Games', 'games'),
    ('Shop', 'shopping_bag'),
    ('Bot', 'bot_sparkle'),
    ('DocumentLock', 'document_lock'),
    ('Refresh', 'arrow_clockwise'),
    ('CheckCircle', 'checkmark_circle'),
    ('DismissCircle', 'dismiss_circle'),
    ('TextT', 'text_t'),
    ('Bolt', 'flash'),
    ('Open', 'open'),
    ('ArrowLeft', 'arrow_left'),
]
CP = {name: 0xE000 + i for i, (name, _) in enumerate(ICONS)}


def build(src_dir, style, family, out_dir):
    names = json.load(open(f'{src_dir}/FluentSystemIcons-{style}.json'))
    font = TTFont(f'{src_dir}/FluentSystemIcons-{style}.ttf')
    cmap = font.getBestCmap()
    chosen = {}
    for name, fluent in ICONS:
        for size in (20, 24, 16, 28):
            key = f'ic_fluent_{fluent}_{size}_{style.lower()}'
            if key in names:
                chosen[CP[name]] = cmap[names[key]]
                break
        else:
            sys.exit(f'missing icon: {fluent} ({style})')
    opts = subset.Options()
    opts.glyph_names = True
    opts.notdef_outline = True
    opts.name_IDs = ['*']
    opts.layout_features = []
    sub = subset.Subsetter(opts)
    sub.populate(glyphs=sorted(set(chosen.values())))
    sub.subset(font)
    table = cmap_format_4(4)
    table.platformID, table.platEncID, table.language = 3, 1, 0
    table.cmap = chosen
    font['cmap'].tables = [table]
    for rec in font['name'].names:
        if rec.nameID in (1, 4, 16):
            rec.string = family
        elif rec.nameID == 6:
            rec.string = family.replace(' ', '')
        elif rec.nameID in (2, 17):
            rec.string = 'Regular'
    out = f'{out_dir}/VaultHawkIcons-{style}.ttf'
    font.save(out)
    print(out, len(chosen), 'icons')


def write_constants(path):
    lines = [
        '// Generated by tools/make_icon_font.py. Do not edit by hand; add icons there and re-run it.',
        'namespace VaultHawk.Models;',
        '',
        '/// <summary>Icon glyphs in the VaultHawk icon fonts (Fluent UI System Icons). XAML: {x:Static m:Ic.Home}.</summary>',
        'public static class Ic',
        '{',
    ]
    for name, fluent in ICONS:
        lines.append(f'    public const string {name} = "\\u{CP[name]:04X}"; // {fluent}')
    lines.append('}')
    open(path, 'w', newline='\n').write('\n'.join(lines) + '\n')
    print(path)


if __name__ == '__main__':
    src = sys.argv[1]
    out = 'src/VaultHawk.Desktop/Assets/Fonts'
    build(src, 'Regular', 'VaultHawk Icons', out)
    build(src, 'Filled', 'VaultHawk Icons Filled', out)
    write_constants('src/VaultHawk.Desktop/Models/Ic.cs')

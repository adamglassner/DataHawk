"""Builds DataHawk's icon fonts from Microsoft's Fluent UI System Icons (MIT) and writes the matching C# constants.

Each icon gets a private-use code point; the app refers to icons by name through the Ic class (Models/Ic.cs),
e.g. Text="{x:Static m:Ic.Home}" in XAML or Ic.Home in code.

    python tools/make_icon_font.py <path to fluentui-system-icons/fonts>

Output: src/DataHawk.Desktop/Assets/Fonts/DataHawkIcons-{Regular,Filled}.ttf and src/DataHawk.Desktop/Models/Ic.cs
"""
import json, sys
from fontTools import subset
from fontTools.ttLib import TTFont
from fontTools.ttLib.tables._c_m_a_p import cmap_format_4

# C# name -> Fluent icon name. Code points are assigned in this order from U+E000, so only ever append.
ICONS = [
    ('Home', 'home'), ('Database', 'database'), ('Table', 'table'), ('TableSimple', 'table_simple'), ('Query', 'database_search'),
    ('Form', 'form'), ('Report', 'document_table'), ('Macro', 'flash'), ('Code', 'code'), ('Link', 'link'),
    ('Key', 'key'), ('Import', 'arrow_import'), ('Export', 'arrow_export'), ('Wrench', 'wrench'), ('FolderOpen', 'folder_open'),
    ('Folder', 'folder'), ('Star', 'star'), ('Search', 'search'), ('ChevronUp', 'chevron_up'), ('ChevronDown', 'chevron_down'),
    ('ChevronLeft', 'chevron_left'), ('ChevronRight', 'chevron_right'), ('More', 'more_horizontal'), ('Settings', 'settings'), ('Sun', 'weather_sunny'),
    ('Moon', 'weather_moon'), ('Add', 'add'), ('Check', 'checkmark'), ('CheckCircle', 'checkmark_circle'), ('Dismiss', 'dismiss'),
    ('Info', 'info'), ('Warning', 'warning'), ('Lock', 'lock_closed'), ('Sparkle', 'sparkle'), ('Cloud', 'cloud'),
    ('Filter', 'filter'), ('FilterOff', 'filter_dismiss'), ('Sort', 'arrow_sort'), ('SortAsc', 'text_sort_ascending'), ('SortDesc', 'text_sort_descending'),
    ('Delete', 'delete'), ('History', 'history'), ('Clock', 'clock'), ('Person', 'person'), ('People', 'people'),
    ('Calendar', 'calendar_ltr'), ('Number', 'number_symbol'), ('TextShort', 'text_t'), ('TextLong', 'text_description'), ('Money', 'money'),
    ('Checked', 'checkbox_checked'), ('Unchecked', 'checkbox_unchecked'), ('Attach', 'attach'), ('Image', 'image'), ('First', 'arrow_previous'),
    ('Last', 'arrow_next'), ('TableAdd', 'table_add'), ('Design', 'table_edit'), ('TableSettings', 'table_settings'), ('Print', 'print'),
    ('Share', 'share'), ('Save', 'save'), ('Copy', 'copy'), ('Cut', 'cut'), ('Paste', 'clipboard_paste'),
    ('Undo', 'arrow_undo'), ('Redo', 'arrow_redo'), ('PanelLeft', 'panel_left'), ('PanelRight', 'panel_right'), ('Document', 'document_text'),
    ('Chart', 'data_bar_vertical'), ('Calculator', 'calculator'), ('Apps', 'apps'), ('Grid', 'grid'), ('Sync', 'arrow_sync'),
    ('Mail', 'mail'), ('DbLink', 'database_link'), ('Totals', 'autosum'), ('Relationships', 'organization'), ('Flowchart', 'flowchart'),
    ('Lightning', 'table_lightning'), ('Download', 'arrow_download'), ('Upload', 'arrow_upload'), ('Eye', 'eye'), ('Edit', 'edit'),
    ('Help', 'question_circle'), ('Pin', 'pin'), ('Tag', 'tag'), ('Pages', 'document_multiple'), ('Freeze', 'table_freeze_column'),
    ('RowAdd', 'table_insert_row'), ('RowDelete', 'table_delete_row'), ('Column', 'text_column_one'), ('Protect', 'shield_lock'), ('Compose', 'compose'),
    ('Globe', 'globe'), ('TextBox', 'textbox'), ('Rows', 'layout_row_two'), ('DocAdd', 'document_add'), ('TableSearch', 'table_search'),
    ('Beaker', 'beaker'), ('Verified', 'shield_checkmark'), ('Compact', 'arrow_counterclockwise'), ('Plug', 'database_plug_connected'), ('Window', 'database_window'),
    ('DataUsage', 'data_usage'), ('Cube', 'cube'), ('Branch', 'branch'), ('Page', 'document_one_page'), ('Paint', 'design_ideas'),
    ('Brush', 'paint_brush'),
    ('Comment', 'comment'),
    ('Play', 'play'),
    ('Stop', 'stop'),
    ('ArrowUp', 'arrow_up'),
    ('ArrowDown', 'arrow_down'),
    ('Refresh', 'arrow_clockwise'),
    ('Archive', 'archive'),
    ('Broom', 'broom'),
    ('DocSearch', 'document_search'),
    ('Split', 'split_vertical'),
    ('Formula', 'math_formula'),
    ('Group', 'group_list'),
    ('TextField', 'text_field'),
    ('ButtonCtl', 'button'),
    ('Images', 'image_multiple'),
    ('EyeOff', 'eye_off'),
    ('Unlock', 'lock_open'),
    ('Pdf', 'document_pdf'),
    ('Bug', 'bug'),
    ('Console', 'window_console'),
    ('DevTools', 'window_dev_tools'),
    ('FolderLink', 'folder_link'),
    ('Unlink', 'link_dismiss'),
    ('List', 'text_bullet_list_ltr'),
    ('Rename', 'rename'),
    ('Duplicate', 'copy_add'),
    ('Reset', 'arrow_reset'),
    ('BarH', 'data_bar_horizontal'),
    ('Tabs', 'tab_desktop'),
    ('ContactCard', 'contact_card'),
    ('Team', 'people_team'),
    ('Tasks', 'task_list_ltr'),
    ('Graduation', 'hat_graduation'),
    ('Pizza', 'food_pizza'),
    ('Enter', 'arrow_enter'),
    ('Exit', 'arrow_exit'),
    ('FilterAdd', 'filter_add'),
    ('ErrorCircle', 'error_circle'),
    ('FormNew', 'form_new'),
    ('MailTemplate', 'mail_template'),
    ('Braces', 'braces'),
    ('MoveRight', 'table_move_right'),
    ('Resize', 'resize'),
    ('Drag', 'drag'),
    ('Font', 'text_font'),
    ('Swap', 'arrow_swap'),
    ('DbMultiple', 'database_multiple'),
    ('DbLightning', 'database_lightning'),
    ('TableLink', 'table_link'),
    ('Wand', 'wand'),
    ('Layout', 'slide_layout'),
    ('MoreVertical', 'more_vertical'),
    ('ZoomIn', 'zoom_in'),
    ('ZoomOut', 'zoom_out'),
    ('PageFit', 'page_fit'),
    ('Clipboard', 'clipboard_text_ltr'),
    ('AlignLeft', 'text_align_left'),
    ('AlignCenter', 'text_align_center'),
    ('AlignRight', 'text_align_right'),
    ('Bold', 'text_bold'),
    ('CalendarAdd', 'calendar_add'),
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
    out = f'{out_dir}/DataHawkIcons-{style}.ttf'
    font.save(out)
    print(out, len(chosen), 'icons')


def write_constants(path):
    lines = [
        '// Generated by tools/make_icon_font.py. Do not edit by hand; add icons there and re-run it.',
        'namespace DataHawk.Models;',
        '',
        '/// <summary>Icon glyphs in the DataHawk icon fonts (Fluent UI System Icons). XAML: {x:Static m:Ic.Home}.</summary>',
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
    out = 'src/DataHawk.Desktop/Assets/Fonts'
    build(src, 'Regular', 'DataHawk Icons', out)
    build(src, 'Filled', 'DataHawk Icons Filled', out)
    write_constants('src/DataHawk.Desktop/Models/Ic.cs')

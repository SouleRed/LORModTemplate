"""Rebuild font indexes from local vanilla game assets. Requires UnityPy and Pillow."""
import argparse
import json
import struct
from pathlib import Path

import UnityPy
from UnityPy.helpers.TypeTreeGenerator import TypeTreeGenerator


def extract(game, dest):
    data = game / 'LibraryOfRuina_Data'
    scripts = UnityPy.load(str(data / 'globalgamemanagers.assets'))
    ids = {}
    for obj in scripts.objects:
        if obj.type.name == 'MonoScript':
            value = obj.read()
            if value.m_ClassName in ('TMP_FontAsset', 'TMP_Settings', 'LocalizedFontSetter'):
                ids[obj.path_id] = value.m_ClassName
    version = next(iter(scripts.assets)).unity_version
    generator = TypeTreeGenerator(version)
    for path in (data / 'Managed').glob('*.dll'):
        if path.name.startswith('UnityEngine') or path.name in (
            'mscorlib.dll', 'Unity.TextMeshPro.dll', 'Assembly-CSharp.dll'
        ):
            generator.load_dll(path.read_bytes())
    fonts, bindings, settings = {}, None, None
    sources = sorted(data.glob('*.assets')) + sorted(
        p for p in data.glob('level*') if p.name[5:].isdigit()
    )
    atlas_dir = dest / 'assets' / 'atlases'
    atlas_dir.mkdir(parents=True, exist_ok=True)
    for path in sources:
        if path.name == 'globalgamemanagers.assets':
            continue
        env = UnityPy.load(str(path))
        env.typetree_generator = generator
        for obj in env.objects:
            if obj.type.name != 'MonoBehaviour':
                continue
            raw = obj.get_raw_data()
            if len(raw) < 32:
                continue
            fid, pid = struct.unpack_from('<iq', raw, 16)
            if fid <= 0 or pid not in ids:
                continue
            if 'globalgamemanagers.assets' not in str(obj.assets_file.externals[fid - 1]):
                continue
            value = obj.read_typetree()

            def resolve(pointer):
                target = pointer.get('m_PathID', 0)
                if not target:
                    return None
                file_id = pointer['m_FileID']
                name = path.name if not file_id else Path(
                    obj.assets_file.externals[file_id - 1].path.replace('\\', '/')
                ).name
                return f'{name}:{target}'

            kind = ids[pid]
            if kind == 'LocalizedFontSetter':
                current = {k: resolve(v) for k, v in value.items()
                           if isinstance(v, dict) and ('Font' in k or 'font_' in k)}
                if bindings is not None and bindings != current:
                    raise RuntimeError('Different language font bindings found; inspect before publishing.')
                bindings = current
                continue
            if kind == 'TMP_Settings':
                settings = {
                    'default': resolve(value['m_defaultFontAsset']),
                    'fallback': [resolve(p) for p in value['m_fallbackFontAssets']],
                }
                continue
            key = f'{path.name}:{obj.path_id}'
            atlases = []
            for n, pointer in enumerate(value['m_AtlasTextures']):
                if not pointer['m_PathID']:
                    continue
                texture = obj.assets_file.objects[pointer['m_PathID']].read()
                image = texture.image
                filename = f'{path.stem}_{obj.path_id}_{n}.png'
                image.save(atlas_dir / filename)
                atlases.append({'url': 'assets/atlases/' + filename,
                                'width': image.width, 'height': image.height})
            glyphs = {g['m_Index']: g for g in value['m_GlyphTable']}
            chars = {}
            for character in value['m_CharacterTable']:
                glyph = glyphs.get(character['m_GlyphIndex'])
                if glyph is None:
                    continue
                rect = glyph['m_GlyphRect']
                chars[str(character['m_Unicode'])] = [
                    glyph['m_AtlasIndex'], rect['m_X'], rect['m_Y'],
                    rect['m_Width'], rect['m_Height'],
                    glyph['m_Metrics']['m_HorizontalAdvance'], glyph['m_Index'],
                ]
            fonts[key] = {
                'name': value['m_Name'], 'file': path.name, 'pathID': obj.path_id,
                'mode': value['m_AtlasPopulationMode'],
                'fallback': [resolve(p) for p in value['m_FallbackFontAssetTable']
                             if p['m_PathID']],
                'atlases': atlases, 'chars': chars,
            }
        print('Read', path.name, flush=True)
    if bindings is None or settings is None:
        raise RuntimeError('Missing font bindings or TMP settings.')
    languages = {
        'cn': ('简体中文', 'cnFont_notoSansCJKsc', 'cnFont_notoSerifCJKsc'),
        'trcn': ('繁體中文', 'cnFont_notoSansCJKsc', 'cnFont_notoSerifCJKsc'),
        'en': ('English', 'krFont_Arita', 'krFont_Namsan'),
        'kr': ('한국어', 'krFont_Arita', 'krFont_Namsan'),
        'jp': ('日本語', 'jpFont_logoTypeGothic', 'jpFont_ShipporiMincho'),
        'default': ('其他语言默认分支', 'font_NotoSerif', 'font_NotoSans'),
    }
    profiles = {}
    for lang, (name, head_key, body_key) in languages.items():
        head, body = bindings[head_key], bindings[body_key]
        profiles[lang] = {'name': name, 'roles': {
            'head': head, 'body': body,
            'card_name': head if lang in ('cn', 'trcn') else body,
            'page_desc': body, 'dice_desc': body, 'keyword': body,
            'buff_tooltip': head,
        }}
    full = {'unityVersion': version, 'profiles': profiles, 'fonts': fonts,
            'settings': settings, 'bindings': bindings}
    (dest / 'assets' / 'font-data.js').write_text(
        'window.RUINA_FONT_DATA=' + json.dumps(full, ensure_ascii=False,
                                             separators=(',', ':')) + ';\n', encoding='utf-8')
    compact = {**full, 'fonts': {
        key: {k: v for k, v in font.items() if k not in ('chars', 'atlases')}
        | {'codepoints': sorted(map(int, font['chars']))}
        for key, font in fonts.items()
    }}
    (dest / 'coverage.json').write_text(json.dumps(compact, ensure_ascii=False,
                                                separators=(',', ':')), encoding='utf-8')
    print('Exported', len(fonts), 'TMP font assets.')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--game', required=True, type=Path)
    parser.add_argument('--out', type=Path, default=Path(__file__).resolve().parent)
    args = parser.parse_args()
    extract(args.game, args.out)

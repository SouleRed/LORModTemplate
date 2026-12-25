"""Offline Library of Ruina font coverage query. Python 3.9+, standard library only."""
import argparse
import collections
import json
import re
import sys
import unicodedata
import xml.etree.ElementTree as ET
from pathlib import Path

ROLES = ('card_name', 'page_desc', 'dice_desc', 'keyword', 'buff_tooltip', 'head', 'body')


class FontIndex:
    def __init__(self, path=None):
        path = path or Path(__file__).with_name('coverage.json')
        self.data = json.loads(Path(path).read_text(encoding='utf-8'))
        self.fonts = self.data['fonts']
        self.characters = {k: set(v['codepoints']) for k, v in self.fonts.items()}

    def chain(self, key, seen=None):
        seen = set() if seen is None else seen
        if not key or key in seen or key not in self.fonts:
            return []
        seen.add(key)
        result = [key]
        for sub in self.fonts[key]['fallback']:
            result.extend(self.chain(sub, seen))
        return result

    def find(self, character, root, allow_default=True):
        cp = ord(character)
        for key in self.chain(root):
            if cp in self.characters[key]:
                return 'primary' if key == root else 'local_fallback', key
        settings = self.data['settings']
        for fallback in settings['fallback']:
            for key in self.chain(fallback):
                if cp in self.characters[key]:
                    return 'global_fallback', key
        if allow_default:
            for key in self.chain(settings['default']):
                if cp in self.characters[key]:
                    return 'default_only', key
        return 'missing', None

    def query(self, text, lang='cn', role='page_desc', allow_default=True):
        root = self.data['profiles'][lang]['roles'][role]
        counts = collections.Counter(c for c in text if c not in '\r\n\t')
        records = []
        for char, count in counts.items():
            status, key = self.find(char, root, allow_default)
            records.append({
                'character': char, 'unicode': f'U+{ord(char):04X}',
                'unicodeName': unicodedata.name(char, 'UNNAMED'), 'count': count,
                'status': status, 'fontKey': key,
                'fontName': self.fonts[key]['name'] if key else None,
            })
        return {
            'language': lang, 'role': role, 'fontKey': root,
            'uniqueCharacters': len(records),
            'summary': dict(collections.Counter(r['status'] for r in records)),
            'characters': records,
            'note': 'Coverage is asset evidence, not a runtime rendering guarantee. '
                    'default_only requires the UI to search the TMP default font.',
        }


def strip_rich_text(text):
    # Recognized TMP tags only; keep mathematical comparisons and arbitrary text.
    return re.sub(r'</?(?:color|size|b|i|u|s|mark|font|material|link|sprite|align|alpha|'
                  r'cspace|mspace|voffset|indent|line-indent|line-height|margin|'
                  r'lowercase|uppercase|smallcaps|nobr|noparse|page|pos|rotate|'
                  r'space|style|sub|sup|width|br)(?=[\s=>/])[^>]*>', '', text,
                  flags=re.IGNORECASE)


def read_xml(path):
    root = ET.parse(path).getroot()
    # Descriptions and visible names, not script IDs, asset paths or XML syntax.
    tags = {'Desc', 'Name', 'LocalizedName', 'BookName', 'Text'}
    return '\n'.join(node.text or '' for node in root.iter()
                     if node.tag in tags and not (node.text or '').strip().lstrip('-').isdigit())


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    source = parser.add_mutually_exclusive_group(required=True)
    source.add_argument('--text')
    source.add_argument('--file', type=Path)
    source.add_argument('--xml', type=Path, help='XML file or directory, scanned recursively')
    source.add_argument('--stdin', action='store_true')
    parser.add_argument('--lang', choices=('cn', 'trcn', 'en', 'jp', 'kr', 'default'), default='cn')
    parser.add_argument('--role', choices=ROLES, default='page_desc')
    parser.add_argument('--strict', action='store_true', help='Exclude TMP default-font candidates')
    parser.add_argument('--literal', action='store_true', help='Keep TMP rich-text tag characters')
    parser.add_argument('--json', action='store_true', help='Emit machine-readable JSON')
    parser.add_argument('--out', type=Path)
    parser.add_argument('--fail-on-missing', action='store_true')
    args = parser.parse_args()
    if args.xml:
        paths = sorted(args.xml.rglob('*.xml')) if args.xml.is_dir() else [args.xml]
        if not paths:
            parser.error('No XML files found.')
        text = '\n'.join(read_xml(p) for p in paths)
    elif args.file:
        text = args.file.read_text(encoding='utf-8-sig')
    elif args.stdin:
        text = sys.stdin.read()
    else:
        text = args.text
    if not args.literal:
        text = strip_rich_text(text)
    report = FontIndex().query(text, args.lang, args.role, not args.strict)
    if args.json:
        output = json.dumps(report, ensure_ascii=False, indent=2)
    else:
        lines = [f'{args.lang} / {args.role} / {report["fontKey"]}',
                 json.dumps(report['summary'], ensure_ascii=False)]
        for record in report['characters']:
            if record['status'] in ('missing', 'default_only'):
                lines.append(f'{record["unicode"]} {record["character"]!r} '
                             f'{record["status"]} {record["fontName"] or ""}')
        output = '\n'.join(lines)
    if args.out:
        args.out.write_text(output + '\n', encoding='utf-8')
    else:
        print(output)
    return 1 if args.fail_on_missing and report['summary'].get('missing', 0) else 0


if __name__ == '__main__':
    raise SystemExit(main())

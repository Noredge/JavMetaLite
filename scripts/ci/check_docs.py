#!/usr/bin/env python3
"""Check repository-relative Markdown links without executing or fetching document content."""
from pathlib import Path, PurePosixPath
import posixpath
import re
import subprocess
from urllib.parse import unquote, urlsplit


def heading_ids(text):
    """Build fragment IDs for the ATX headings used in the project guides."""
    result = set()
    for heading in re.findall(r'^ {0,3}#{1,6}[ \t]+(.+)$', text, re.M):
        slug = re.sub(r'[^\w -]', '', heading.strip().lower()).replace(' ', '-')
        candidate = slug
        suffix = 0
        while candidate in result:
            suffix += 1
            candidate = f'{slug}-{suffix}'
        result.add(candidate)
    return result


def check(root):
    names = set(subprocess.check_output(['git', 'ls-files', '-z'], cwd=root).decode().split('\0'))
    names.discard('')
    # A case-insensitive checkout can resolve links that will break on GitHub.
    # Compare the exact spelling against tracked files and their parent directories.
    paths = names | {str(parent) for name in names for parent in PurePosixPath(name).parents}
    checked = 0
    failures = []
    gallery = set()
    documents = {}
    for name in sorted(name for name in names if name.endswith('.md')):
        path = root / name
        if not path.is_file():
            failures.append(f'Missing document: {name}')
            continue
        # A heading in an example block is not a navigation target.
        documents[name] = re.sub(r'^ {0,3}(`{3,}|~{3,})[^\n]*\n.*?^ {0,3}\1[ \t]*$', '',
                                 path.read_text(encoding='utf-8'), flags=re.M | re.S)
    anchors = {name: heading_ids(text) for name, text in documents.items()}
    for name, text in documents.items():
        targets = re.findall(r'\[[^\]]*\]\(([^)]+)\)', text)
        targets.extend(re.findall(r"""<img\b[^>]*?\bsrc\s*=\s*["']([^"']+)["']""", text, re.I))
        for target in targets:
            target = target.strip('<>')
            url = urlsplit(target)
            if url.scheme or url.netloc or not (url.path or url.fragment):
                continue
            checked += 1
            rel = posixpath.normpath(posixpath.join(posixpath.dirname(name), unquote(url.path))) if url.path else name
            if rel not in paths or not (root / rel).exists():
                failures.append(f'{name}: missing, untracked or incorrectly cased link: {target}')
            elif url.fragment and rel in anchors and unquote(url.fragment) not in anchors[rel]:
                failures.append(f'{name}: missing heading: {target}')
            elif name == 'docs/SCREENSHOTS.md':
                gallery.add(rel)
    if 'docs/SCREENSHOTS.md' in names:
        for name in sorted(names - gallery):
            if name.startswith('docs/images/') and name.lower().endswith('.png'):
                failures.append(f'Screenshot missing from docs/SCREENSHOTS.md: {name}')
    return checked, failures


if __name__ == '__main__':
    count, failures = check(Path.cwd())
    if failures:
        raise SystemExit('\n'.join(failures))
    print(f'DOCUMENT LINKS PASS: {count} repository-relative links')

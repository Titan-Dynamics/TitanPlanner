"""The app's texts, from its source, for the catalogs in this folder (es.po, fr.po, de.po).

    python texts.py              what each catalog lacks, how many of its texts the app doesn't have, and what is wrong in it
    python texts.py missing es   the texts es.po lacks, as entries to fill in and add to it
    python texts.py all          every text

A text is English as it is in the code or a neutral .resx. What is put into one ("{n} logs", "Baud " + baud, "{0:0.0} m") is
{0}, {1}... in the order it comes. A translation can leave one out or move it. skip.txt has what is found but isn't a text, a
line each, quoted as in the catalogs.
"""
import os
import re
import subprocess
import sys
import xml.etree.ElementTree as ET

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.normpath(os.path.join(HERE, '..', '..', '..'))

# the code with texts that show
FOLDERS = ('Antenna/', 'Controls/', 'GCSViews/', 'GeoRef/', 'Grid/', 'Joystick/', 'Log/', 'NoFly/', 'Plugin/', 'Radio/', 'Swarm/',
           'Utilities/', 'Warnings/', 'plugins/FaceMap/', 'plugins/Shortcuts/', 'Plugins/',
           'ExtLibs/ArduPilot/', 'ExtLibs/Controls/', 'ExtLibs/ExtGuided/', 'ExtLibs/MissionPlanner.Stats/',
           'ExtLibs/OSDConfigurator/', 'ExtLibs/SimpleGrid/', 'ExtLibs/Strings/', 'ExtLibs/Utilities/', 'ExtLibs/Comms/')
FILES = ('Common.cs', 'MagCalib.cs', 'MainV2.cs', 'MainV2.Designer.cs', 'MainV2.resx', 'Program.cs', 'Script.cs', 'Splash.cs',
         'Splash.Designer.cs', 'temp.cs', 'temp.Layout.cs', 'temp.Designer.cs', 'temp.resx')
NOT = ('plugins/example', 'Plugins/example', 'Plugins/OpenDroneID2/', 'Plugins/TerrainMakerPlugin/', 'ExtLibs/Controls/netstandard2.0/',
       'ExtLibs/Utilities/UAVCAN/', 'Controls/LRHDashboard', 'ExtLibs/Utilities/XTermRBGColors.cs', 'ExtLibs/Utilities/paramchanges',
       'ExtLibs/Utilities/LogOutput.cs', 'ExtLibs/Utilities/ParameterMetaData', 'ExtLibs/Utilities/mavgraph.cs', 'Utilities/httpserver.cs',
       'ExtLibs/Utilities/GeoRefImageBase.cs', 'Utilities/ThemeManager.cs', 'Utilities/UsageStats.cs', 'ExtLibs/Utilities/Tracking.cs',
       'ExtLibs/Utilities/ExceptionReport.cs',
       'Controls/PPS/', 'ExtLibs/Utilities/Translations.cs', 'Controls/DevopsUI', 'ExtLibs/Utilities/nfz/', 'ExtLibs/Controls/AGauge.cs',
       'Controls/Map3D/Rendering/', 'Controls/Map3D/Terrain/', 'ExtLibs/Utilities/DFLog', 'ExtLibs/Utilities/ubx_m8p.cs',
       'ExtLibs/Utilities/Septentrio.cs', 'ExtLibs/Utilities/SignedFW.cs', 'Utilities/BoardDetect.cs', 'Utilities/SSHTerminal.cs',
       'ExtLibs/ArduPilot/Mavlink/CameraDefinition.cs', 'GCSViews/ConfigurationView/ConfigTerminal', 'Utilities/AirMarket.cs',
       'ExtLibs/Utilities/AutoConnect.cs', 'ExtLibs/Utilities/adsb.cs', 'Utilities/CaptureMJPEG', 'ExtLibs/Comms/CommsWinUSB.cs',
       'GCSViews/ConfigurationView/ConfigAteryx', 'Utilities/POGO', 'ExtLibs/Utilities/px4uploader', 'Controls/OSDVideo',
       'Log/LogDownloadscp', 'ExtLibs/ArduPilot/Joystick/')

TOKEN = re.compile(r'''
    (?P<comment>//[^\n]*|/\*.*?\*/)
  | (?P<char>'(?:\\.|[^'\\\n])+')
  | (?P<verbatim>(?:\$@|@\$|@)"(?:[^"]|"")*")
  | (?P<text>\$?"(?:\\.|[^"\\\n])*")
  | (?P<word>[A-Za-z_@][A-Za-z0-9_]*)
  | (?P<number>\d[\w.]*)
  | (?P<mark>=>|==|!=|&&|\|\||\?\?|\?\.|\+=|\+\+|<=|>=|\S)
''', re.X | re.S)

STOPS = {',', ';', '?', ':', '=', '=>', '==', '!=', '&&', '||', '??', '+=', 'return', 'case', '<', '>', '<=', '>=', 'in', '#', 'when', 'throw'}
OPEN, CLOSE = {'(': ')', '[': ']', '{': '}'}, {')': '(', ']': '[', '}': '{'}


def literal(token):
    """A literal's text, with {} for each hole of an interpolated one."""
    interpolated = '$' in token[:2]
    verbatim = '@' in token[:2]
    body = token[token.index('"') + 1:-1]
    if verbatim:
        body = body.replace('""', '"')
    parts, text, i = [], '', 0
    while i < len(body):
        c = body[i]
        if not verbatim and c == '\\' and i + 1 < len(body):
            n = body[i + 1]
            if n in 'ux':
                m = re.match(r'[0-9A-Fa-f]{1,4}', body[i + 2:])
                text += chr(int(m[0], 16)) if m else ''
                i += 2 + (len(m[0]) if m else 0)
                continue
            text += {'n': '\n', 'r': '\r', 't': '\t', '0': '\0', 'a': '', 'b': ''}.get(n, n)
            i += 2
            continue
        if interpolated and c in '{}':
            if body[i:i + 2] in ('{{', '}}'):
                text += c
                i += 2
                continue
            depth, j = 0, i
            while j < len(body):
                depth += {'{': 1, '}': -1}.get(body[j], 0)
                if depth == 0:
                    break
                j += 1
            parts += [text, None]
            text = ''
            i = j + 1
            continue
        text += c
        i += 1
    return parts + [text]


def sentences(source):
    """Each expression with a text in it: (its parts, None for a value; what it is given to; its line)."""
    tokens = [(m.lastgroup, m.group(0), m.start()) for m in TOKEN.finditer(source) if m.lastgroup != 'comment']
    match, stack = {}, []
    for i, (kind, t, _) in enumerate(tokens):
        if kind != 'mark':
            continue
        if t in OPEN:
            stack.append(i)
        elif t in CLOSE:
            while stack and OPEN[tokens[stack[-1]][1]] != t:
                stack.pop()
            if stack:
                match[i] = stack[-1]
                match[stack.pop()] = i

    def left(i):
        while i >= 0:
            t = tokens[i][1]
            if tokens[i][0] == 'mark' and t in CLOSE and i in match:
                i = match[i] - 1
                continue
            if t in STOPS or t in OPEN or t in CLOSE or t == '+':
                return i
            i -= 1
        return i

    def right(i):
        while i < len(tokens):
            t = tokens[i][1]
            if tokens[i][0] == 'mark' and t in OPEN and i in match:
                i = match[i] + 1
                continue
            if t in STOPS or t in CLOSE or t in OPEN or t == '+':
                return i
            i += 1
        return i

    used = set()
    for i, (kind, t, at) in enumerate(tokens):
        if kind not in ('text', 'verbatim') or i in used:
            continue
        # the operands of the sum it is one of
        start = left(i - 1)
        while start >= 0 and tokens[start][1] == '+':
            start = left(start - 1)
        operands, j = [], start + 1
        while True:
            end = right(j)
            operands.append((j, end))
            if end >= len(tokens) or tokens[end][1] != '+':
                break
            j = end + 1
        parts = []
        for a, b in operands:
            if b - a == 1 and tokens[a][0] in ('text', 'verbatim'):
                used.add(a)
                parts += literal(tokens[a][1])
            elif b > a:
                parts.append(None)
                if a <= i < b:
                    # "text".Something, or one of a call's own: as it is
                    parts = None
                    break
        if parts is None:
            used.add(i)
            parts = literal(t)
        given = [tokens[k][1] for k in range(max(0, start - 6), start + 1)]
        after = tokens[i + 1][1] if i + 1 < len(tokens) else ''
        yield parts, given, after, source.count('\n', 0, at) + 1


def joined(parts, formats):
    out, n = '', 0
    for part in parts:
        if part is None:
            # two values with nothing between are one
            if not re.search(r'\{\d+\}$', out):
                out += '{%d}' % n
                n += 1
        else:
            out += part
    if formats:
        out = re.sub(r'\{(\d+)[^{}]*\}', r'{\1}', out)
    return out


def tidy(text):
    """As the app looks it up: without access keys, line ends of one kind, no space round it, nor a colon or dots after it."""
    text = text.replace('\r\n', '\n').replace('\r', '\n')
    text = re.sub(r'&(.)', r'\1', text) if re.search(r'&[A-Za-z&]', text) else text
    text = text.strip()
    while re.match(r'^\{\d+\}\s*(?=\n)', text):
        text = re.sub(r'^\{\d+\}\s*\n', '', text).strip()
    # numbered from 0, whatever was before them
    order = []
    for n in re.findall(r'\{(\d+)\}', text):
        if n not in order:
            order.append(n)
    if order and '0' not in order:
        text = re.sub(r'\{(\d+)\}', lambda m: '{%d}' % order.index(m[1]), text)
    return re.sub(r'\s*(?::|\.\.\.|\u2026)$', '', text) if not re.search(r'\{\d+\}(:|\.\.\.|\u2026)$', text) else text


QUIET = {'log', 'Console', 'Debug', 'Trace', 'DllImport', 'Regex', 'Settings', 'GetBoolean', 'GetInt32', 'GetFloat', 'GetDouble', 'ContainsKey',
         'GetString', 'GetValue', 'GetField', 'GetProperty', 'GetMethod', 'Category', 'Tracking', 'UsageStats', 'AddFeature', 'AddOnce',
         'TimerName', 'ApplyResources', 'GetObject', 'Obsolete', 'SuppressMessage', 'GuidAttribute', 'nameof', 'XmlElement', 'JsonProperty',
         'GetParam', 'setParam', 'SwitchEntry', 'ShowScreen', 'Guid', 'Font', 'FontFamily', 'WriteLine', 'EnumMember', 'Export', 'StringFormat'}


def shows(text, given, after, line):
    words = re.sub(r'\{\d+\}', ' ', text)
    if not re.search(r'[A-Za-z]{2}', words):
        return False
    if any(a in QUIET for a in given) and 'Format' not in given:
        return False
    if re.search(r'\blog\.(Info|Debug|Error|Warn|Fatal)|Console\.|Settings\.Instance|\[DllImport|case "|#region', line):
        return False
    if after in ('==', '!=') or given and given[-1] in ('==', '!=') or given[-2:] == ['case'] or given and given[-1] == 'case':
        return False
    if given[-1:] == ['['] or after == ']':
        return False
    # paths, addresses, file filters, names in code, formats, parameters
    if re.search(r'://|\\\\|^[\w.-]+\.\w{2,5}$|\|\*|^\*\.|^[./~]|</|^<|^\w+=|[{}]|;$|\\$', words):
        return False
    if re.match(r'^[A-Z0-9_{}*/.-]*_[A-Z0-9_{}*/.-]*$', text) or re.match(r'^[a-z]+([A-Z][a-z0-9]*)+$', text) or re.match(r'^\w+_\w+$', text):
        return False
    if re.match(r'^[a-z0-9_{}.,/-]+$', text) and ' ' not in text:
        return False
    if '{' in text and len(re.findall('[A-Za-z]', words)) < 3:
        return False
    # a name put together, or a command
    if re.search(r'\{\d+\}[A-Z0-9_]+(\W?$|\W?\{)', text) and not re.search('[a-z]{3}', words):
        return False
    if re.search(r'^\{\d+\}[A-Za-z][\w.]*$|\w \w+=\w|^(mkdir|udpsrc|rtspsrc|ihex|verf|recv|Authorization)\b|0x|\(\(\{|--\w', text):
        return False
    if text in WORDS:
        return True
    # colors, NMEA, code, abbreviations, names of classes and controls
    if re.match(r'^[#$@^]|^\(\?', text) or re.search(r'\buniform |\bif test|\bgl_|!=|&&|\[A-Z', text) or re.match(r'^[A-Z0-9+/.-]{1,8}$', text):
        return False
    if line and re.match(r'^_?[A-Z][A-Za-z]*[a-z0-9][A-Z][A-Za-z0-9]*$', text) and text not in BRAND:
        return False
    return True


# what looks like a name in code and is a text
BRAND = {'AutoHide'}
# words in capitals that aren't abbreviations
WORDS = {'FLY', 'PLAN', 'SETUP', 'CONFIG', 'HELP', 'CONNECT', 'ARMED', 'DISARMED', 'SAFE', 'LOST', 'FAILSAFE', 'EMERG', 'ALERT', 'CRIT',
         'ERROR', 'WARN', 'NOTICE', 'INFO', 'DEBUG'}

KEYS = re.compile(r'\.(Text|ToolTip|HeaderText|ToolTipText|Items\d*|Caption|Description|LabelText|desc|Label)$')


def of_resx(path):
    for data in ET.parse(path).getroot().findall('data'):
        name, value = data.get('name'), data.findtext('value') or ''
        if data.get('type') or data.get('mimetype') or name.startswith('>>'):
            continue
        if '.' in name and not KEYS.search(name) and '/Strings' not in path:
            continue
        yield re.sub(r'\{(\d+)[^{}]*\}', r'{\1}', value)


def texts():
    """Every text, with the first place it is in."""
    files = subprocess.run(['git', 'ls-files', '-co', '--exclude-standard', '*.cs', '*.resx'], cwd=ROOT, capture_output=True, text=True,
                           encoding='utf-8', check=True).stdout.split('\n')
    found, skip = {}, skipped()
    for path in files:
        if not path or path.startswith(NOT) or not (path.startswith(FOLDERS) or path in FILES) or not os.path.exists(os.path.join(ROOT, path)):
            continue
        if path.endswith('.resx'):
            if re.search(r'\.[a-z]{2,3}(-[A-Za-z]+)*\.resx$', path):
                continue
            for text in of_resx(os.path.join(ROOT, path)):
                text = tidy(text)
                if text not in skip and shows(text, [''], '', ''):
                    found.setdefault(text, path)
            continue
        with open(os.path.join(ROOT, path), encoding='utf-8-sig', errors='replace') as file:
            source = file.read()
        designer = path.lower().endswith('.designer.cs')
        lines = source.split('\n')
        for parts, given, after, number in sentences(source):
            if designer and not (given[-1:] == ['='] and given[-2:-1] in (['Text'], ['HeaderText'], ['ToolTipText']) or 'SetToolTip' in given or 'AddRange' in given):
                continue
            formats = 'Format' in given or 'AppendFormat' in given
            text = tidy(joined(parts, formats))
            if path.endswith('/CurrentState.cs'):
                # the units the planner is set to go there: "Altitude (alt)" shows as "Altitude (m)"
                text = re.sub(r'\((dist|speed|alt)\)$', '({0})', text)
            if text not in skip and shows(text, given, after, lines[number - 1]):
                found.setdefault(text, '%s:%d' % (path, number))
                bare = re.sub(r' \([^()]*\)$', '', text)
                if path.endswith('/CurrentState.cs') and bare not in skip and shows(bare, [''], '', ''):
                    # the dashboard has the units apart
                    found.setdefault(bare, '%s:%d' % (path, number))
    return found


def skipped():
    with open(os.path.join(HERE, 'skip.txt'), encoding='utf-8') as file:
        return {unquote(line.strip()[1:-1]) for line in file if line.startswith('"')}


def unquote(text):
    return re.sub(r'\\(.)', lambda m: {'n': '\n', 't': '\t'}.get(m[1], m[1]), text)


def quote(text):
    return '"%s"' % text.replace('\\', '\\\\').replace('"', '\\"').replace('\n', '\\n').replace('\t', '\\t')


def catalog(path):
    entries, key, into = {}, '', ''
    with open(path, encoding='utf-8') as file:
        for line in file:
            m = re.match(r'(msgid|msgstr|) ?"(.*)"$', line.strip())
            if not m:
                continue
            into = m[1] or into
            if m[1] == 'msgid':
                key = ''
            if into == 'msgid':
                key += unquote(m[2])
            elif key:
                entries[key] = entries.get(key, '') + unquote(m[2])
    return entries


def wrong(entries):
    for text, said in entries.items():
        if not said:
            yield text, 'not translated'
        has, had = set(re.findall(r'\{\d+\}', said)), set(re.findall(r'\{\d+\}', text))
        if has - had:
            yield text, 'has a value its text has not: ' + said
        elif said and any(not re.search(r'[a-z]' + re.escape(a), text) for a in had - has):
            yield text, 'lacks a value: ' + said
        if tidy(text) != text:
            yield text, 'is looked up as ' + tidy(text)


def main():
    sys.stdout.reconfigure(encoding='utf-8')
    command = sys.argv[1] if len(sys.argv) > 1 else ''
    all_texts = texts()
    if command == 'all':
        for text, place in all_texts.items():
            print('#: %s\nmsgid %s\n' % (place, quote(text)))
        return
    if command == 'missing':
        entries = catalog(os.path.join(HERE, sys.argv[2] + '.po'))
        for text, place in all_texts.items():
            if text not in entries:
                print('#: %s\nmsgid %s\nmsgstr ""\n' % (place, quote(text)))
        return
    for name in sorted(a for a in os.listdir(HERE) if a.endswith('.po')):
        entries = catalog(os.path.join(HERE, name))
        print('%s: %d texts, %d missing, %d not in the app' % (name, len(entries), sum(a not in entries for a in all_texts),
                                                               sum(a not in all_texts for a in entries)))
        for text, fault in wrong(entries):
            print('   %s %s' % (quote(text), fault))


if __name__ == '__main__':
    main()

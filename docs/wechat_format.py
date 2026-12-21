"""A Markdown article as an article for a WeChat Official Account: one HTML file where every element carries its
style inline, because the account's editor keeps only inline styles.

Made for docs/whats-new.md, and the shape of that article is known here (its labels, its table of before and
after, its closing pointers); another article with the same shape reads the same way. What every article needs
— a code block that comes through the paste as it was written — is in code_html(), and why in
微信公众号排版注意事项.md at the root of the repository.

The article is a <section id="article">; a small toolbar above it (not part of the article) copies it to the
clipboard. In the browser: open the file, press 「复制正文」, paste into the editor of the account.

Usage: wechat_format.py <article.md> <out.html>        (needs Pygments: python3 -m pip install pygments)
"""
import html
import re
import sys

from pygments import lex
from pygments.lexers.dotnet import CSharpLexer

# ---- colors ------------------------------------------------------------------------------------------------------------------------------------------------
INK = "#1F2937"             # headings, strong
BODY = "#3F4550"            # text
MUTED = "#6B7280"
ACCENT = "#4338CA"          # indigo-700
ACCENT_SOFT = "#EEF2FF"     # indigo-50
ACCENT_DEEP = "#3730A3"     # indigo-800
RULE = "#E5E7EB"             # the border of a card (not to be confused with CODE_LINE, the style of a line of code)
CODE_BG = "#1E293B"         # slate-800, the box of a built-in dialog
CODE_HEAD = "#111827"
C_TEXT, C_PUNCT, C_COMMENT = "#E2E8F0", "#CBD5E1", "#7F8EA3"
C_STRING, C_KEYWORD, C_TYPE, C_ATTRIBUTE = "#86EFAC", "#C4B5FD", "#FBD38D", "#6EE7B7"
C_NUMBER, C_TAG, C_FUNCTION = "#FDBA74", "#7DD3FC", "#93C5FD"
MONO = "Menlo, Monaco, Consolas, 'Courier New', monospace"
SANS = "-apple-system, BlinkMacSystemFont, 'Helvetica Neue', 'PingFang SC', 'Hiragino Sans GB', 'Microsoft YaHei', sans-serif"


def style(**props):
    return "; ".join(name.replace("_", "-") + ": " + value for name, value in props.items() if value is not None)


def esc(text):
    return html.escape(text, quote=False)


# ---- the code of a block, colored -----------------------------------------------------------------------------------------------------------------------------
def color_of(ttype):
    name = str(ttype)
    if name.startswith("Token.Comment"):
        return C_COMMENT
    if name.startswith("Token.Literal.String"):
        return C_STRING
    if name.startswith("Token.Literal.Number"):
        return C_NUMBER
    if name in ("Token.Keyword.Type", "Token.Name.Builtin"):
        return C_TYPE
    if name.startswith("Token.Keyword"):
        return C_KEYWORD
    if name.startswith("Token.Name.Attribute") or name.startswith("Token.Name.Decorator"):
        return C_ATTRIBUTE
    if name.startswith("Token.Name.Function"):
        return C_FUNCTION
    if name.startswith("Token.Name.Class") or name.startswith("Token.Name.Namespace"):
        return C_TYPE
    if name.startswith("Token.Operator") or name.startswith("Token.Punctuation"):
        return C_PUNCT
    return C_TEXT


def csharp_tokens(code):
    """(text, color) for a piece of C#: a whole block, or one expression inside markup."""
    out = []
    for ttype, value in lex(code, CSharpLexer(stripnl=False, ensurenl=False)):
        if value:
            out.append((value, color_of(ttype)))
    return out


def matching(text, i):
    """The index after the bracket that closes the one at i; strings inside are skipped."""
    depth = 0
    while i < len(text):
        if text[i] == '"':
            i += 1
            while i < len(text) and text[i] != '"':
                i += 2 if text[i] == "\\" else 1
            i += 1
            continue
        if text[i] == "(":
            depth += 1
        elif text[i] == ")":
            depth -= 1
            if depth == 0:
                return i + 1
        i += 1
    return len(text)


def markup_flags(lines):
    """Which lines of a .arazor block are markup: those outside a @code block."""
    flags, in_code = [], False
    for line in lines:
        if re.match(r"@code\s*\{", line):
            in_code = True
        flags.append(not in_code)
        if in_code and line == "}":
            in_code = False
    return flags


CODE_ATTRIBUTES = ("@on", "@bind", "@template", "@key", "@ref")


def markup_tokens(lines, flags):
    """(text, color) for markup and the C# inside it."""
    out = []
    in_comment = False
    for line, is_markup in zip(lines, flags):
        if not is_markup:
            out.extend(csharp_tokens(line + "\n"))
            continue
        i, plain, in_tag, attribute = 0, [], False, ""

        def flush():
            if plain:
                out.append(("".join(plain), C_TEXT))
                del plain[:]

        while i < len(line):
            if in_comment:                                   # @* ... *@, which may end on a later line
                end = line.find("*@", i)
                end = len(line) if end < 0 else end + 2
                out.append((line[i:end], C_COMMENT))
                in_comment = end == len(line) and not line.endswith("*@")
                i = end
                continue
            c = line[i]
            if c == "<" and i + 1 < len(line) and (line[i + 1].isalpha() or line[i + 1] == "/"):
                flush()
                j = i + 1 if line[i + 1] == "/" else i
                k = j + 1
                while k < len(line) and (line[k].isalnum() or line[k] in ":_-."):
                    k += 1
                out.append((line[i:j + 1], C_PUNCT))
                out.append((line[j + 1:k], C_TAG))
                in_tag = True
                i = k
                continue
            if in_tag and c == ">":
                flush()
                out.append((">", C_PUNCT))
                in_tag = False
                i += 1
                continue
            if in_tag and c == "/" and line.startswith("/>", i):
                flush()
                out.append(("/>", C_PUNCT))
                in_tag = False
                i += 2
                continue
            if in_tag and c == '"':                          # the value of an attribute: to the quote that closes it
                flush()
                out.append(('"', C_PUNCT))
                j, depth = i + 1, 0
                while j < len(line):
                    if line[j] == "(":
                        depth += 1
                    elif line[j] == ")":
                        depth -= 1
                    elif line[j] == '"' and depth == 0:
                        break
                    j += 1
                value = line[i + 1:j]
                if value.startswith("@"):                   # a C# expression: the @ says so, then it is C#
                    out.append(("@", C_KEYWORD))
                    out.extend(csharp_tokens(value[1:]))
                elif attribute.startswith(CODE_ATTRIBUTES):
                    out.extend(csharp_tokens(value))
                else:
                    out.append((value, C_STRING))
                if j < len(line):
                    out.append(('"', C_PUNCT))
                i = j + 1
                continue
            if in_tag and (c.isalpha() or c in "@_"):        # the name of an attribute
                flush()
                k = i
                while k < len(line) and (line[k].isalnum() or line[k] in "@_:-"):
                    k += 1
                attribute = line[i:k]
                out.append((attribute, C_ATTRIBUTE))
                i = k
                continue
            if in_tag and c == "=":
                flush()
                out.append(("=", C_PUNCT))
                i += 1
                continue
            if c == "@" and i + 1 < len(line):
                nxt = line[i + 1]
                flush()
                if nxt == "*":
                    in_comment = True
                    continue
                if nxt == "(":
                    end = matching(line, i + 1)
                    out.append(("@", C_KEYWORD))
                    out.extend(csharp_tokens(line[i + 1:end]))
                    i = end
                    continue
                if nxt.isalpha():                             # @code, @if, @foreach, @using …; with (…) that is C#
                    k = i + 1
                    while k < len(line) and (line[k].isalnum() or line[k] == "-"):
                        k += 1
                    out.append((line[i:k], C_KEYWORD))
                    i = k
                    if i < len(line) and line[i] == "(":
                        end = matching(line, i)
                        out.extend(csharp_tokens(line[i:end]))
                        i = end
                    continue
            plain.append(c)
            i += 1
        flush()
        out.append(("\n", C_TEXT))
    return out


CODE_LINE = style(margin="0", padding="0", white_space="nowrap")
NBSP = "\u00a0"
COLUMN = 8                  # px: the width of one column of the code's letters at 13px (Menlo is 7.8)


def line_html(row):
    """The pieces of one line as colored spans, every space of the code a no-break space.

    The editor of the account folds the spaces of pasted text and drops a piece of text that is only spaces —
    which took the newlines between the lines, and the one space between two colors ("new Setter" came out as
    "newSetter"). A no-break space is not one of those spaces; and no span holds spaces only, so that there is
    nothing to drop even where no-break spaces are folded too."""
    runs = []
    for text, color in row:
        text = text.replace(" ", NBSP)
        if runs and runs[-1][1] == color:
            runs[-1][0] += text
        else:
            runs.append([text, color])
    runs[-1][0] = runs[-1][0].rstrip(NBSP)                      # nothing hangs off the end of a line
    merged = []
    for text, color in runs:
        if not text:
            continue
        if merged and (merged[-1][1] == color or not text.strip(NBSP)):
            merged[-1][0] += text                               # spaces alone ride with what precedes them
        else:
            merged.append([text, color])
    return "".join('<span style="color: %s">%s</span>' % (color, esc(text).replace(NBSP, "&nbsp;")) for text, color in merged)


def code_html(body, lang):
    """A block of code as one block element per line: the editor of the account drops the newlines of pasted
    text, so no line depends on one. The indentation of a line is the padding of its element, so that it is
    not a matter of spaces at all."""
    lines = body.split("\n")
    tokens = csharp_tokens(body) if lang == "csharp" else markup_tokens(lines, markup_flags(lines))
    rows, current = [], []
    for text, color in tokens:
        for number, piece in enumerate(text.split("\n")):
            if number:
                rows.append(current)
                current = []
            if piece:
                current.append((piece, color))
    rows.append(current)
    while rows and not rows[-1]:
        rows.pop()
    out = []
    for row in rows:
        leading = "".join(text for text, _ in row)
        indent = len(leading) - len(leading.lstrip(" "))
        if not leading.strip():                                 # an empty line
            out.append('<section style="%s"><br></section>' % CODE_LINE)
            continue
        left, rest = indent, []
        for text, color in row:
            if left:
                take = min(left, len(text) - len(text.lstrip(" ")))
                text, left = text[take:], left - take
            if text:
                rest.append((text, color))
        box = CODE_LINE if not indent else style(margin="0", padding="0 0 0 %dpx" % (indent * COLUMN), white_space="nowrap")
        out.append('<section style="%s">%s</section>' % (box, line_html(rest)))
    return "".join(out)


def origin_of(body, lang):
    """Where the code is from, as its first comment line says; '' where it does not say."""
    first = body.split("\n", 1)[0].strip()
    m = re.match(r"^@\*\s*(.*?)\s*\*@$", first) if lang == "razor" else re.match(r"^//\s?(.*)$", first)
    if not m:
        return ""
    return re.sub(r"（摘录[^）]*）", "", m.group(1)).strip(" ：:，,")


# ---- prose -------------------------------------------------------------------------------------------------------------------------------------------------
LABELS = {                   # a label without its full stop: what its tag says, and its kind
    "原来卡在哪": ("原来卡在哪", "old"), "现在": ("现在", "new"), "现在的写法": ("现在的写法", "new"),
    "为什么这样设计": ("为什么这样设计", "why"), "边界": ("边界", "limit"),
}
TAG = {
    "old": dict(background_color="#F3F4F6", color="#4B5563"),
    "new": dict(background_color=ACCENT_SOFT, color=ACCENT),
    "why": dict(background_color="#E0E7FF", color=ACCENT_DEEP),
    "limit": dict(background_color="#FEF3C7", color="#92400E"),
}
INLINE = re.compile(r"`([^`]+)`|\*\*(.+?)\*\*|\[([^\]]+)\]\(([^)\s]+)\)")


def tag(kind, shown=None, first=False):
    text = shown or next(text for text, k in LABELS.values() if k == kind)
    return '<span style="%s">%s</span>' % (
        style(display="inline-block", padding="1px 9px", margin_right="8px" if first else "6px", border_radius="999px",
              font_size="13px", font_weight="bold", line_height="1.6", vertical_align="1px", letter_spacing="0.5px",
              **TAG[kind]), text)


def inline_code(text, where="new"):
    if where == "heading":
        return '<code style="%s">%s</code>' % (style(font_family=MONO, font_size="17px", color=ACCENT), esc(text))
    old = where == "old"
    short = len(text) <= 22                                 # a short one stays whole; a long one may break anywhere
    look = style(font_family=MONO, font_size="14px", color="#4B5563" if old else ACCENT,
                 background_color="#F3F4F6" if old else ACCENT_SOFT, padding="2px 5px", margin="0 1px", border_radius="4px",
                 white_space="nowrap" if short else None, word_break="normal" if short else "break-all")
    return '<code style="%s">%s</code>' % (look, esc(text))


CJK = r"[\u4e00-\u9fff\u3400-\u4dbf“”‘’（）《》「」『』、，。：；！？]"


def spaced(text):
    """A space where Chinese meets a Latin letter or a digit; the text of the article keeps to that habit."""
    text = re.sub(r"(?<=%s)(?=[A-Za-z0-9])" % CJK, " ", text)
    return re.sub(r"(?<=[A-Za-z0-9%%])(?=%s)" % CJK, " ", text)


def plain(text):
    return spaced(re.sub(r" → ", '<span style="color: #9CA3AF;"> → </span>', esc(text)))


def inline(text, where="new"):
    out, at = [], 0
    for m in INLINE.finditer(text):
        out.append(plain(text[at:m.start()]))
        skip = 0
        if m.group(1) is not None:
            out.append(inline_code(m.group(1), "heading" if where == "heading" else "old" if where == "old" else "new"))
        elif m.group(2) is not None:
            label = LABELS.get(m.group(2).rstrip("。"))
            if label:
                if text[m.end():m.end() + 3] == " → ":      # a tag and the arrow after it stay on one line
                    out.append('<span style="white-space: nowrap">%s<span style="%s">&nbsp;→</span></span>' % (
                        tag(label[1], label[0]), style(color="#9CA3AF")))
                    skip = 3
                else:
                    out.append(tag(label[1], label[0]))
            else:
                out.append('<strong style="%s">%s</strong>' % (style(color=INK, font_weight="bold"), inline(m.group(2), where)))
        else:
            out.append('<span style="%s">%s</span>' % (style(color=ACCENT, font_weight="bold"), inline(m.group(3), where)))
        at = m.end() + skip
    out.append(plain(text[at:]))
    return "".join(out)


# ---- read the Markdown into blocks --------------------------------------------------------------------------------------------------------------------------
source, target = sys.argv[1], sys.argv[2]
lines = open(source, encoding="utf-8").read().split("\n")
blocks, i = [], 0
while i < len(lines):
    line = lines[i]
    if not line.strip():
        i += 1
        continue
    m = re.match(r"^(#{1,6}) (.*)$", line)
    if m:
        blocks.append(("heading", len(m.group(1)), m.group(2)))
        i += 1
        continue
    m = re.match(r"^```(\w*)\s*$", line)
    if m:
        j = i + 1
        while lines[j] != "```":
            j += 1
        blocks.append(("code", m.group(1), "\n".join(lines[i + 1:j])))
        i = j + 1
        continue
    if line.startswith("|"):
        rows = []
        while i < len(lines) and lines[i].startswith("|"):
            cells = [c.strip() for c in lines[i].strip().strip("|").split("|")]
            if not all(re.fullmatch(r"-{3,}", c) for c in cells):
                rows.append(cells)
            i += 1
        blocks.append(("table", rows))
        continue
    if line.startswith("- "):
        items = []
        while i < len(lines) and lines[i].startswith("- "):
            items.append(lines[i][2:])
            i += 1
        blocks.append(("list", items))
        continue
    paragraph = [line.strip()]
    i += 1
    while i < len(lines) and lines[i].strip() and not re.match(r"^(#|```|\||- )", lines[i]):
        paragraph.append(lines[i].strip())
        i += 1
    blocks.append(("para", "".join(paragraph)))

# ---- the article ------------------------------------------------------------------------------------------------------------------------------------------
P = style(margin="0 0 18px", text_align="left")
STRONG = style(color=INK, font_weight="bold")
out, part, section, first_paragraph = [], None, "", True
title_text = ""
for block in blocks:
    kind = block[0]
    if kind == "heading":
        level, text = block[1], block[2]
        if level == 1:
            title_text = text
            title, has_subtitle, subtitle = text.partition("：")
            title = re.sub(r"\d+\.\d+\.\d+", lambda m: '<span style="%s">%s</span>' % (style(color=ACCENT), m.group(0)),
                           spaced(esc(title)))
            out.append('<h1 style="%s">%s</h1>' % (
                style(margin="0", text_align="center", font_size="23px", font_weight="bold", line_height="1.45",
                      color=INK, letter_spacing="0.5px"), title))
            if has_subtitle:
                out.append('<p style="%s">%s</p>' % (
                    style(margin="6px 0 0", text_align="center", font_size="15px", color=MUTED, letter_spacing="2px"), esc(subtitle)))
            out.append('<section style="%s"></section>' % style(
                width="40px", height="4px", margin="18px auto 26px", background_color=ACCENT, border_radius="2px"))
            continue
        section, part = text, None
        m = re.match(r"^(\d+)\.\s+(.*)$", text)
        number = '<span style="%s">%s.</span> ' % (style(color=ACCENT), m.group(1)) if m else ""
        rest = m.group(2) if m else text
        out.append('<h2 style="%s">%s%s</h2>' % (
            style(margin="46px 0 20px", padding="0 0 0 12px", border_left="5px solid " + ACCENT, font_size="20px",
                  font_weight="bold", line_height="1.5", color=INK), number, inline(rest, "heading")))
        if section == "进一步阅读":
            out.append('<p style="%s">README 在仓库 <span style="%s">github.com/lesliebeijing/Arazor</span> 里。'
                       '公众号文章里点不开站外链接，请复制这个地址到浏览器打开。</p>' % (
                           style(margin="0 0 14px", font_size="14px", color=MUTED, line_height="1.75"),
                           style(font_family=MONO, color=BODY)))
        continue
    if kind == "code":
        lang, body = block[1], block[2]
        chip = ""
        if part in ("old", "new"):
            chip = '<span style="%s">%s</span>' % (
                style(display="inline-block", padding="0 7px", margin_right="8px", border_radius="4px", font_size="12px",
                      font_weight="bold", line_height="1.7", vertical_align="1px",
                      background_color="#475569" if part == "old" else "#6366F1",
                      color="#E2E8F0" if part == "old" else "#FFFFFF"), "以前" if part == "old" else "现在")
        origin = origin_of(body, lang)
        dots = "".join('<span style="%s"></span>' % style(
            display="inline-block", width="10px", height="10px", margin_right="5px", border_radius="50%",
            background_color=color, vertical_align="middle") for color in ("#FC5D5D", "#FDBC40", "#33C748"))
        header = ('<section style="%s">%s<span style="%s">%s</span>%s<span style="%s">%s</span></section>' % (
            style(padding="9px 12px", background_color=CODE_HEAD, font_size="12px", line_height="1.6", color="#94A3B8",
                  border_radius="10px 10px 0 0", white_space="nowrap", overflow="hidden"),
            dots, style(margin_left="8px", vertical_align="1px"), ".cs" if lang == "csharp" else ".arazor",
            chip, style(vertical_align="1px", color="#CBD5E1" if origin else None), esc(origin)))
        # The lines sit in one container that slides sideways on a phone. A line is an element and its spaces are
        # no-break spaces, so that the lines are the lines whether or not the editor keeps either style.
        out.append('<section style="%s">%s<section style="%s">%s</section></section>' % (
            style(margin="16px 0 24px", border_radius="10px", background_color=CODE_BG, font_family=MONO), header,
            style(margin="0", padding="14px 14px 16px", overflow_x="auto", font_size="13px", line_height="1.7",
                  color=C_TEXT, **{"-webkit-overflow-scrolling": "touch"}),
            code_html(body, lang)))
        continue
    if kind == "table":
        out.append('<section style="%s">' % style(margin="6px 0 26px"))
        for name, before, after in block[1][1:]:
            out.append('<section style="%s"><p style="%s">%s</p><p style="%s">%s%s</p><p style="%s">%s%s</p></section>' % (
                style(margin="0 0 10px", padding="13px 14px", border="1px solid " + RULE, border_radius="10px",
                      background_color="#FAFAFB"),
                style(margin="0 0 8px", font_size="16px", font_weight="bold", color=INK), inline(name),
                style(margin="0 0 5px", font_size="15px", line_height="1.75", color="#4B5563"), tag("old", "以前", first=True), inline(before, "old"),
                style(margin="0", font_size="15px", line_height="1.75", color=BODY), tag("new", "现在", first=True), inline(after)))
        out.append("</section>")
        continue
    if kind == "list":
        items = ['<li style="%s">%s</li>' % (style(margin="0 0 10px", line_height="1.85", text_align="left"), inline(item))
                 for item in block[1]]
        out.append('<ul style="%s">%s</ul>' % (style(margin="0 0 18px", padding_left="22px", list_style_type="disc"), "".join(items)))
        continue

    text = block[1]
    label = re.match(r"^\*\*([^*]+)\*\*", text)
    if label and label.group(1).rstrip("。") in LABELS:
        shown, kind = LABELS[label.group(1).rstrip("。")]
        part = kind if kind in ("old", "new") else None if kind == "why" else "limit"
        rest = text[label.end():].strip()
        if not rest and kind == "why":                      # 「为什么这样设计」 on its own: a small heading
            part = "why"
            out.append('<p style="%s"><span style="%s">%s</span></p>' % (
                style(margin="28px 0 12px", font_size="16px", font_weight="bold", color=INK),
                style(border_left="4px solid " + ACCENT, padding_left="9px"), shown))
            continue
        if not rest:                                        # 「现在。」 on its own: a tag on a line of its own, before the code
            part = kind if kind in ("old", "new") else "limit"
            out.append('<p style="%s">%s</p>' % (style(margin="0 0 14px"), tag(kind, shown, first=True)))
            continue
        if kind == "limit":                                 # 「边界」: a note in amber
            part = "limit"
            out.append('<section style="%s"><p style="%s">%s%s</p></section>' % (
                style(margin="6px 0 20px", padding="12px 14px", background_color="#FFFBEB", border_radius="8px"),
                style(margin="0", font_size="15px", line_height="1.8", color="#57430A"), tag(kind, first=True), inline(rest, "new")))
            continue
        out.append('<p style="%s">%s%s</p>' % (P, tag(kind, first=True), inline(rest, kind)))
        continue
    if first_paragraph:                                     # the one sentence the release is about
        first_paragraph = False
        out.append('<section style="%s"><p style="%s">%s</p></section>' % (
            style(margin="0 0 22px", padding="14px 16px", background_color=ACCENT_SOFT, border_radius="10px",
                  border_left="4px solid " + ACCENT),
            style(margin="0", font_size="16px", line_height="1.85", color=INK),
            inline(text).replace("<strong style=\"%s\">" % STRONG, "<strong style=\"%s\">" % style(color=ACCENT, font_weight="bold"))))
        continue
    out.append('<p style="%s">%s</p>' % (P, inline(text)))

out.append('<section style="%s"></section>' % style(
    width="36px", height="3px", margin="52px auto 6px", background_color="#D1D5DB", border_radius="2px"))

article = '<section id="article" style="%s">\n%s\n</section>' % (
    style(font_size="16px", line_height="1.85", color=BODY, letter_spacing="0.5px", text_align="left", font_family=SANS,
          word_break="break-word"), "\n".join(out))

PAGE = """<!doctype html>
<html lang="zh-CN">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>__TITLE__（公众号版）</title>
<style>
  html, body { margin: 0; background: #EDEEF0; }
  body { font-family: -apple-system, BlinkMacSystemFont, "Helvetica Neue", "PingFang SC", "Hiragino Sans GB", "Microsoft YaHei", sans-serif; }
  #bar { position: sticky; top: 0; z-index: 9; display: flex; flex-wrap: wrap; align-items: center; gap: 10px; padding: 12px 16px;
         background: #1F2937; color: #E5E7EB; font-size: 14px; user-select: none; }
  #bar button { padding: 7px 14px; border: 0; border-radius: 6px; background: #4338CA; color: #fff; font-size: 14px; cursor: pointer; }
  #bar button.ghost { background: #374151; color: #E5E7EB; }
  #bar button.ghost.on { background: #6366F1; color: #fff; }
  #status { color: #A5B4FC; }
  #sheet { box-sizing: border-box; width: 100%; max-width: 375px; margin: 0 auto; padding: 26px 16px 60px;
           background: #fff; transition: max-width .15s; }
  @media (max-width: 480px) { #sheet { padding: 20px 14px 40px; } }
</style>
</head>
<body>
<div id="bar">
  <button id="copy" type="button">复制正文</button>
  <button id="w375" class="ghost on" type="button">手机宽度</button>
  <button id="w677" class="ghost" type="button">编辑器宽度</button>
  <span id="status">复制后，到公众号编辑器的正文里直接粘贴</span>
</div>
<div id="sheet">
__ARTICLE__
</div>
<script>
  var sheet = document.getElementById('sheet'), status = document.getElementById('status');
  document.getElementById('copy').onclick = function () {
    var range = document.createRange(), selection = window.getSelection();
    range.selectNodeContents(document.getElementById('article'));
    selection.removeAllRanges(); selection.addRange(range);
    var ok = document.execCommand('copy');
    selection.removeAllRanges();
    status.textContent = ok ? '已复制。到公众号编辑器的正文里粘贴（Ctrl/⌘+V）。' : '没能复制：请在正文里手动全选、复制。';
  };
  function width(pixels, button, other) {
    sheet.style.maxWidth = pixels + 'px';
    button.classList.add('on'); other.classList.remove('on');
  }
  var w375 = document.getElementById('w375'), w677 = document.getElementById('w677');
  w375.onclick = function () { width(375, w375, w677); };
  w677.onclick = function () { width(677, w677, w375); };
</script>
</body>
</html>
"""

with open(target, "w", encoding="utf-8") as handle:
    handle.write(PAGE.replace("__TITLE__", html.escape(title_text, quote=False)).replace("__ARTICLE__", article))
print("written:", target, "|", len(out), "elements |", sum(1 for b in blocks if b[0] == "code"), "code blocks")

"""Rebuild the 32 px bioaugmentation RSIs from layered pixel grids with Python and Pillow."""

import json
from pathlib import Path

from PIL import Image

OUT = Path(__file__).resolve().parents[3] / "Resources/Textures/_WG/BioAugments"
# Monolith steel, cyan glass, violet-black resin, xenonid lime, vascular red, amber.
RAMPS = {
    "0123456789": "151824 212330 373a4b 474a5b 606375 707387 9497ab c5c7d4 dfe0e8 edeff7",
    "ABCDEFG": "143047 24546a 277790 379ca6 68cbc7 a9e0da d2fffa",
    "abcdef": "100a18 241c34 423556 655784 9282ab c9b6db",
    "lmnop": "283604 465e07 93ad20 c7df78 e9f9b5",
    "qrstuv": "400f32 842043 c43954 ea758b ffab9c ffe6cc",
    "xyz": "994828 d47f20 ffc765",
}
PAL = {key: tuple(bytes.fromhex(value)) for keys, values in RAMPS.items()
       for key, value in zip(keys, values.split(), strict=True)}


class Cell:
    """Draw named parts in stacking order on a common canvas."""

    def __init__(self):
        self.layers = {}

    def part(self, name, x, y, art, mirror=False):
        layer = self.layers.setdefault(name, Image.new("RGBA", (32, 32)))
        for j, row in enumerate(art.strip("\n").splitlines()):
            for i, key in enumerate(row):
                if key == ".":
                    continue
                pos = (x - i if mirror else x + i, y + j)
                if not all(0 <= v < 32 for v in pos):
                    raise ValueError((name, pos))
                layer.putpixel(pos, (*PAL[key], 255))

    def flatten(self):
        image = Image.new("RGBA", (32, 32))
        for layer in self.layers.values():
            image.alpha_composite(layer)
        return image


def suppressant():
    cell = Cell()
    cell.part("Needle", 5, 19, """
.....64
....76
...76
..76
.76
76
""")
    cell.part("Ampoule", 8, 11, """
........16
.......17E6
......17GED6
.....17GEEDC6
....17GEEDDCC6
...17GEEDDCCB1
..17GEEDDCCB1
.17GEEDDCCB1
176EEDDCCB1
1466DDCCB1
.1446CCB1
..1146B1
....111
""")
    cell.part("Dose marks", 11, 15, "....B\n.....C\n..B\n...C\nB\n.C")
    cell.part("Sleeve", 14, 7, """
.......16
......1776
.....179976
....17997776
...1799777661
..17997776641
.16797776641
1C467776641
.1C4676641
..1C46641
...1C441
....111
""")
    cell.part("Cross", 18, 10, """
..C
.CCC
CCCCC
.CCC
..C
""")
    cell.part("Safety cap", 20, 5, """
...11
..1zy1
.1zzyy1
16zyyyx1
.16yyx1
..16x1
...11
""")
    return cell


def hands(left):
    positions = ((20, 18, 1), (10, 18, -1), (19, 18, 1), (17, 18, -1)) if left else (
        (10, 18, -1), (20, 18, 1), (13, 18, 1), (11, 18, -1))
    cells = []
    for x, y, direction in positions:
        cell = Cell()
        cell.part("Sleeve", x, y, "y\n.76\n.67\n...6\n....6\n.....4", direction < 0)
        cell.part("Ampoule", x, y + 2, "..E\n..EC\n...C", direction < 0)
        cells.append(cell)
    return cells


def heart():
    cell = Cell()
    cell.part("Arteries", 9, 4, """
......qq...qq
.....qtsq.qtsq
.....qusq.qsrq
..qq.qtsqqtsrq...qq
.qtsqqtsrtsrq...qsq
.qtsrqtstrrq..qqtsq
..qtsrrsrrrqqqtsrq
..qrstrrrrssssrrq
...qrsrrrsrrrqqq
....qrrrrrrrq
""")
    cell.part("Ventricles", 6, 10, """
.......qqqqqqq
.....qqstttssrqq
...qqtuuuuttsssrq
..qtvvuttttssrrsrq
.qtvutttsssrqrsssrq
.qtutssrrrqqrrrtssq
quutssrrqqsstsrrtrq
quttssrqstttssrrsrq
qtsssrqstttssssrrq
qssrrqstttsssssrrq
.qrrqstttsssssrrq
..qqrsttssssrrrq
...qrsssssrrrrq
....qrrsrrrrrq
.....qqrrrqqq
.......qqq
""")
    cell.part("Parasitic vessels", 7, 9, """
..b.......bc
..cb.....bcd
...cb...bcd
....bcbcdcb
.....bdcb..cc
....cdcb.cc..cb
..cdcb.bcb....c
.bcb....bc
.bc......bc
bc........bc
c.........bc
.........bc
........bc
.......bc
""")
    return cell


def muscle():
    cell = Cell()
    cell.part("Tendons", 4, 4, """
..................eede
.................efed
................efed
..............deffed
.............defed
............defed
...........defed
""")
    cell.part("Tendons", 4, 19, """
....defeed
....effed
...effed
..efeed
.efed
efed
ed
""")
    cell.part("Fibers", 6, 7, """
...........qqqqqq
.........qqstutsrq
.......qqsuttssrsq
......qsuutssrrstq
.....qsuutssrsttsq
....qsutssrstttsrq
...qsttsrstuttsrrq
...qtssrstuttsrsrq
..qssrrstuttsrstq
..qsrstuutssrsttq
.qsrstuutssrstsrq
.qrstutssrsstsrq
.qrsttssrsttsrq
.qstssrstttsrq
.qssrstttssrq
..qrsstssrqq
...qrrrqqq
....qqq
""")
    cell.part("Sheath", 7, 9, """
............e
.............de
..............dd
""")
    cell.part("Sheath", 7, 18, "ed\n.de\n..de\n...dde\n.....dd")
    return cell


def dermis():
    cell = Cell()
    for i, plate in enumerate((
        """
........aaaaaa
.....aaadefeeedaa
...aadeeeeeddcccbba
..adfeddcbbbbcccccba
.afedcbbaaaaabbbbccba
aeddbaaadccbaaaaabbcba
adbaaacdeeeedcbcaaabba
abaadeedcccdeddccbbaaa
.adecbbbaaabbbcccccba
.adbbaaa...aaabbccbba
..aaa.........aaaaaa
""",
        """
......aaa
...aaadeedaa
.aadeeddddccbaa
adeeccbbbccccbba
adcbbaaaaabbbcba
.abaa.....aaaba
..a.........aa
""",
        """
...aaaaa
.aaadeddba
.aedddcccba
adcbbbbbbcba
abaacdcbaaba
.aadedcccaa
..adcccbba
...abbbba
....abba
.....aa
""",
    )):
        cell.part(f"Plate {i + 1}", (5, 8, 10)[i], (5, 13, 18)[i], plate)
    cell.part("Keel", 13, 6, """
..f
..e
..d
..c
..a
.onm
..n
..m
..a
.onm
..n
..m
..a
.onm
..n
..m
..a
..d
..c
""")
    return cell


def membrane():
    cell = Cell()
    cell.part("Lids", 4, 8, """
.........aaaaaa
......aaaddeeedaaa
....aadfeeddccdddcaa
...afedccbaaaabbccdda
..aeddbaaa.....aaabcca
.aedba.............abca
adcb................aba
aba..................aa
.aca................aca
..ada..............adb
...acca..........accba
....abccaa....aaccbba
......abbccccccbbba
.........aaaaaa
""")
    cell.part("Sclera", 5, 12, """
......bbbbbbbbbb
....bcdefffeeddcbb
..bcdeeffffeeeddccb
bcdeefffffeeeeeeddcbb
bdeeeeeeeeeeeeddddccb
.bddddddddddddddcccb
..bccdddddddddccccb
....bbccccccccbbb
......bbbbbbbbb
""")
    cell.part("Iris", 11, 12, """
..allllla
.anonalna
anponalonm
aopolaalon
aponlaalon
aonnlaalnm
anmnmalnm
.almnalml
..allall
""")
    cell.part("Glint", 12, 13, "fp\npp\n...p")
    return cell


def mycelium():
    cell = Cell()
    cell.part("Rhizome", 4, 4, """
.........bc.........bc
....d.....bc.......bc
....cb....cd......cd
....dc....de.....cd
.....db...dc...bcd
.....cdb..cb..bcd....de
.bc...cdeccb.bcd....dc
..cdc...cddcbcd...bcd
...bcdeedecdedc.bcd
......bbcdedddcddc
........bcdcdbbcbb
...cdddccbccb...ccdeeed
..cd...bbcddb.....bbbccd
.cd....cdecddb.......dc
bc....cdcb.cdccbd......
....bcdc...bc.bbcdc
...cdd...cdec...bcdc
..cdc....dbcc....bcdc
..db...cd..dcb.....bcd
.cd...cd...cdc
.....cd.....de
....cdc......d
....ed
""")
    cell.part("Nodules", 4, 3, """
........no.........noo
...on..opn........opon
..opon..mm.........mm
...mm
""")
    cell.part("Nodules", 4, 8, "....................no\nno.................opon\nom..................mm")
    cell.part("Nodules", 4, 17, """
on
om
...................on
..................opon
.on................mm
opon
.mm.........on
...no......opon
..opon......mm
...mm
""")
    cell.part("Spore bulb", 11, 10, """
...bbb
..bcdecbb
.befefedcb
beffppeedb
bfpppooocb
bepoonnmb
bdonnmmb
.bdmmlb
..bbbb
""")
    return cell


def artwork():
    yield "suppressant", "icon", [suppressant()]
    for side in ("left", "right"):
        yield "suppressant", "inhand-" + side, hands(side == "left")
    for implant in (mycelium, dermis, muscle, membrane, heart):
        yield "implants", implant.__name__, [implant()]


def build(folder):
    specs = {}
    for meta in folder.glob("*.rsi/meta.json"):
        for state in json.loads(meta.read_text(encoding="utf-8"))["states"]:
            specs[meta.parent.stem, state["name"]] = state
    for pack, name, cells in artwork():
        state = specs.pop((pack, name))
        count = sum(map(len, state["delays"])) if "delays" in state else state.get("directions", 1)
        if count != len(cells):
            raise ValueError(f"{pack}/{name} requires {count} cells")
        sheet = Image.new("RGBA", (32 * count, 32))
        for index, cell in enumerate(cells):
            sheet.paste(cell.flatten(), (index * 32, 0))
        sheet.save(folder / (pack + ".rsi") / (name + ".png"))
    if specs:
        raise ValueError(f"Missing art for {list(specs)}")


if __name__ == "__main__":
    build(OUT)

"""Rebuild the bioaugmentation RSIs from layered pixel grids with Python and Pillow."""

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

    def __init__(self, size=(32, 32)):
        self.size = size
        self.layers = {}

    def part(self, name, x, y, art, mirror=False):
        layer = self.layers.setdefault(name, Image.new("RGBA", self.size))
        for j, row in enumerate(art.strip("\n").splitlines()):
            for i, key in enumerate(row):
                if key == ".":
                    continue
                pos = (x - i if mirror else x + i, y + j)
                if not all(0 <= v < bound for v, bound in zip(pos, self.size)):
                    raise ValueError((name, pos))
                layer.putpixel(pos, (*PAL[key], 255))

    def flatten(self):
        image = Image.new("RGBA", self.size)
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


def surge():
    cell = Cell()
    cell.part("Gland", 4, 5, """
...............bbbb
............bbbdeedb
..........bbdefffedcb
........bbdeffedddccb
......bbdeeedccbbccb
.....bdefedccb...bb
....bdeedccb
...bdeedccb........bb
..bdeedccb.......bbdcb
..bedccbb......bbdeedcb
.bddccb......bbdeffedcb
.bdccb......bdeffeddccb
.bccb......bdefeddcccb
..bb......bdeeddcccb
.........bdeeddcccb
........bdeeddcccb
.......bddddcccb
.......bdddccbb
........bcccbb
.........bbb
""")
    cell.part("Impulse", 8, 3, """
............qqq
...........qzzq
..........qzzxq
.........qzzyq
........qzzyxq
.......qzzyxq
......qzzyyxq
.....qzzyyxq
....qzzyyyxqqqqqqq
...qzzzzzzzzzzzzyq
..qzyyyyyyyyyyyxq
.qzyyyyyyyyyyyxq
qzyyyyyyyyyyyxq
qxxxxxxxyyyyxq
.qqqqqqzyyyxq
......qzyyxq
.....qzyyxq
.....qzyxq
....qzyxq
...qzyxq
...qyxq
..qyxq
.qyxq
.qxq
..q
""")
    return cell


def clot():
    cell = Cell()
    cell.part("Droplet", 6, 3, """
.........qq
........qtsq
........qtsq
.......qutsrq
......qutsrrq
......qusssrq
.....qutsssrqq
....qutsssssrrq
...qutsssssssrrq
..qutttssssssrrrq
..qutttssssssssrq
.qutttsssssssssrrq
.qutttsssssssssrrq
qutttssssssssssrrrq
qutttssssssssssrrrq
qtttsssssssssssrrrq
qtttssssssssssrrrrq
qsttsssssssssrrrrrq
.qssssssssssrrrrrq
.qrssssssssrrrrrrq
..qrrssssrrrrrrrq
...qrrrrrrrrrrrq
....qqrrrrrrrqq
......qqqqqqq
""")
    cell.part("Glint", 9, 13, """
..u
.uv
uv
u
""")
    cell.part("Seal", 15, 15, """
....bbb
...bpppb
...bpnpb
.bbbpnnbbbb
bppppnnnnnmb
bponnnnnnnmb
bmmmmnnmmmmb
.bbbmnnmbbb
...bmnnmb
...bmnnmb
....bbbb
""")
    return cell


def sense():
    cell = Cell()
    cell.part("Receptors", 3, 5, """
....bb.............bb
...bfb.............beb
..bebb.............bdeb
.bedb..bb.......bb..bdeb
.bedb.bfb.......beb.bdeb
bedb.bedb.......bdeb.bdeb
bedb.bdb.........bdb.bdeb
bdcb.bdcb.......bccb.bdcb
bdcb.bcb.........bcb.bdcb
bccb..b...........b..bccb
bccb.................bccb
bccb..b...........b..bccb
bdcb.bcb.........bcb.bdcb
bdcb.bccb.......bccb.bdcb
bdcb.bdb.........bdb.bccb
.bdb.bddb.......bddb.bcb
.bddb.bdb.......bdb.bdcb
..bdb..bb.......bb..bcb
...bdb.............bcb
....bb.............bb
""")
    cell.part("Pulse", 3, 7, """
..........aa
.........aGa
.........aGa
.........aFaa
........aFGFa
........aEaEa..aa
.......aFEaDEaaGa
.......aEaaCEaFGFa
aGGFFFFEa.aCEFECDEEEEEEEa
.aaaaaaa...aEECaCCDDDDDa
...........aECa.aaaaaaa
...........aECa
............aEa
............aDa
............aCa
.............a
""")
    return cell


def gauge():
    """32 x 64. The HUD clips the fluid to rows 10 through 53 and moves its surface."""
    chamber, fluid, surface, glass = (Cell((32, 64)) for _ in range(4))
    chamber.part("Reservoir", 6, 8, "\n".join(["01644444433333333210"] * 48))
    fluid.part("Resin", 8, 10, "\n".join(["bcbaaaaaaaaaaabb"] * 44))
    fluid.part("Interference", 8, 10, """
bccbaaaaaaaaabcc
bccbaaaaaaaaabdc
bcdbbaaaaaaaaced
bcddcbaaaaaabcdd
bccedcbaaaaacdec
bbdFedcbaaaacucb
bbdeFedcbbbctbcb
bbcdEFedcccdcbbb
bbccdeEFedccbaab
bbbcdddeEFutcbaa
bbabcccdddtFutcb
baaaabbbccddtuEt
baaaaaaabbccdtut
baaaaaaaaabccdtd
baaaaaaaaaabccdc
baaaaaaaaaaabbcc
baaaaaaaaaaaabcb
baaaaaaaaaaaabbb
baaaaaaaaaaaaabb
baaaaaaaaaaaaabb
baaaaaaaaaaaaabb
baaaaaaaaaaaabbb
baaaaaaaaaaabccb
bbaaaaaaaaabccdb
bcbaaaaaaabccdec
bccbaaaaabcdeEed
bcccbbaabcdeEedc
bbccccccdeFEdccb
bbcdtueEFEedccbb
bbduFEeedddcbbab
bduEddcccbbbaaab
bcedccbbbaaaaaab
bccbcbaaaaaaaaab
bcbbbaaaaaaaaaab
bcbaaaaaaaaaaabb
bbbaaaaaaaaaaabb
bbaaaaaaaaaaaabb
bbaaaaaaaaaaaabb
bbaaaaaaaaaaaabb
bbbaaaaaaaaaaabb
bcbaaaaaaaaaabcb
bccbaaaaaaaabccb
bcddcbbbbbbbcddb
bccddccccccddccb
""")
    surface.part("Meniscus", 8, 0, """
...dEEFFGGFue...
.dEFeddddddetuEd
FEedccccccccdeEF
.edEEEEeeddcccd.
...bccdddeeee...
""")
    glass.part("Walls", 5, 8, "\n".join(["0165..............3210"] * 48))
    glass.part("Reflection", 9, 11, "\n".join(["F"] * 8 + ["E"] * 6 + ["D"] * 4))
    glass.part("Reflection", 9, 33, "D\nE\nE")
    glass.part("Reflection", 9, 39, "\n".join(["D"] * 11))
    for i in range(9):
        glass.part("Scale", 19 if i % 2 == 0 else 21, 12 + i * 5, "7777" if i % 2 == 0 else "66")
    glass.part("Cap", 3, 0, """
.......000000000000
....000667777777666000
..0067799999999977766400
.067766444444444466776640
.076444666777776664446640
01677666666666666666664410
06466777777777777776644410
04446666666666666664444110
01144444444444444444411110
.001111111111111111111100
....000000000000000000
""")
    glass.part("Socket", 3, 53, """
..000................000
.041100000000000000001140
06444111111111111111144410
06776666666666666666664410
04667777777777777776664410
01446666666666666664441110
.014444444444444444411110
..0011111111111111111100
.....0000000000000000
""")
    glass.part("Indicator", 11, 57, """
.00000000.
0177777710
0166666610
.00000000.
""")
    return {"chamber": chamber, "liquid": fluid, "surface": surface, "glass": glass}


def spines():
    cell = Cell()
    for x, y in ((4, 5), (10, 3), (15, 7)):
        cell.part("barbs", x, y, """
...........a
.........afb
.......aafb
......afeeb
.....afedea
....afedea
....afdda
...afeda
..afedb
..aedcb
.aedcba
aecbba
acba
aba
""")
    cell.part("gland", 4, 13, """
.....aa
...aattba
..atusttra...aa
.atsrrqtsraaatsa
atsqccbrstrauttra
asrcdecbqtsrsqsrb
arqceecbbrsrqccba
abqedcbturrbccba
.abdccsutsqbbba
..abbstssrqbba
...abrrrqqbaa
....abbbbaa
.....aaaa
""")
    return cell


def tendril():
    cell = Cell()
    cell.part("hook", 4, 4, """
...........aaaaaaaa
.........aaddeffeebaa
........aeeddddddeedba
.......aedcbbbbbccdedba
......aeca..aaaaabcceda
......ada..a.....abcdca
...........acba...aceda
............adeba.abdca
.............addcbbceca
..............abcccedba
...............abcddba
...............abccba
""")
    cell.part("coil", 4, 11, """
...aaaaa.........aa
..atuutraa......abba
.atsrrsttra....abrra
atsqbbbrttra..abrssa
atrb...abtsrabbrtsra
asqa....abrsruttsrba
asa......abrsrsrrba
arba......abbqbbba
assba.......aaaaa
arttrbaa
abstsstsraaa
.abrrsrtuttsraaa
..aabqrrssttsrsraaa
....aaaabbqrrssttsrra
........aaabbbrrsttsqa
............aaabbrrrqa
................aabbaa
""")
    return cell


def transfusion():
    cell = Cell()
    cell.part("drop", 6, 3, """
.........aa
........atta
.......atuta
.......atusta
......atuusra
.....atutssra
.....attssssta
....attssssstra
...atutssrsstra
..atuutssrrsstra
.atuutssrrrqsstra
.attusssrrqqqstra
attutsssrrqqqsstra
atuutsssrrqqqqstra
atutsssrrqqqqqssra
attssssrrqqqqqssra
asssssrrqqqqqqsrra
.arssrrqqqqqqrrqa
.arrrrqqqqqqrrrqa
..aqqqqqqqrrrrqa
...abqqrrrrrqqa
....aabqqqqqba
......aaaaaa
""")
    cell.part("cross", 15, 14, """
....aaaaa
....aGGFa
....aGFEa
....aGFEa
aaaaaGFEaaaaa
aGGGGGFFGGGFa
aGFFFFFFFFFEa
aEEEEEFEEEEEa
aaaaaEFEaaaaa
....aEFEa
....aEFEa
....aEEEa
....aaaaa
""")
    return cell


def acid():
    cell = Cell()
    cell.part("gland", 3, 5, """
.....aaaaa...........aa
...aaeeeddaa.......aapo
..aedcccddeca....aapona
.aedcbbbcdeecaaappomma
aedcpopnmbcdeeeonmmaa
aecoponnnmbcccnmmaa
adbpnonmnmbbbaaaa
adbonnpmmla
acbnonnmmla
abcmnmmmla
.abclllba
..abbbba
...aaaa
""")
    cell.part("drips", 7, 12, """
.................a
................aoa
....a..........apoa
...aoa.........aona
..apona.........aa
..aonma
...ala....aa
....a....aoa
........apona
.......apoonma
.......aonnnma
........ammma
..aaa....aaa......aa
aanonmaaaaaaaa..aaooa
ammmnononooonnnaaonma
.aalllmmmmmnmmmmmmla
...aaaaaalllllaaaaa
.........aaaaa
""")
    return cell


def shroud():
    cell = Cell()
    cell.part("cyst", 4, 8, """
..........aaaaaa
........aazzzyyxa
.....aaazzyyyyzxxa
....azyzyyxxyyzxxaaa
...azyxyxxxyyzzyxxyxa
..azzyxxxxyyzzzzyxxyxa
..ayxxxxyyzzzzyyxxxyya
.aaxyxxyzyyyyyxxxxyxxa
azyxxyyyyyyxxxxxxxxyyya
ayxxxyyyxxxxcccxxyyzyya
axxxxxxxxccdeedcxxxyyxa
abxxbbxccdeffedcbbxxxba
.abbccbcdeedddccbbxbba
..abddcbccccccbbcccbba
...abbddccccbbbddcbba
.....aabbccdddccbaa
........aabbbbba
""")
    cell.part("motes", 3, 4, """
.................yz
.....za......z...xy
...x.......y..........x
.yz....yx...........zza
.xy..................x
.......................y
...y...........z
.......................a
.x....................yz
.......................x
""")
    return cell


def boil():
    cell = Cell()
    cell.part("vapor", 6, 3, """
......sa........aa
.....ata...a...ara
.....ara..asa.ara
......as..ata.ata
..aa..ata.ara.asa
.ata.ara..ata..ara
.ara..a....aa..ata
..aa...........aa
""")
    cell.part("bubbles", 4, 10, """
.........aaaaa
....aa..atvutqa...aaa
...atra.atssrqa..atuta
....aa..assrrqa..asrqa
.........arrqa....aaa
...aaaaa..aaa.aaaaa
..atuutraa...atvutraa
.atvutsrtraaatusssrtra
.atussrrrsuttssrsrrsra
.atssrrqrsutssrqqrrsra
.arsrrqqrsstsrqqqrrrqa
..arrqqbqrrsrrqqqrrqa
.aabqbccbbqqrqqbqqqbaa
abccbbddcbbqqqbbcccbba
.abedccdddcccccdedcba
..abddccccddddddcbba
...aabbccccccccbba
......aabbbbbbaa
""")
    return cell


def barb():
    cell = Cell()
    cell.part("shaft", 12, 6, """
..a...a
..aca.a
..adsaa
.aefeda
.aefeda
acededca
.aedeca
..aeda
..aeda
..afca
..aeca
..aeca
..aeca
...eda
...eda
...da
...ea
...ea
...e
...f
""")
    return cell


def strand():
    cell = Cell()
    for y in range(0, 32, 8):
        cell.part("cord", 12, y, """
.asutrqa
.attsrqa
.atrssqa
asrqttra
asrrutsq
.artutqa
.astsrqa
.atrssqa
""")
    return cell


def field(kind, frame):
    """Keep the footprint still while the bubbles, spores and vapor change phase."""
    cell = Cell()
    for y in range(32):
        for x in range(32):
            u, v = 2 * x - 31, 2 * y - 31
            r = u * u + v * v
            grain = (x * 79 + y * 137 + x * y * 39) % 97
            phase = (x * 7 + y * 13 + grain + frame) % 4
            if r > 960 - grain:
                continue
            if kind == "pool":
                tone = "l" if r > 810 else "n" if r > 680 else "m"
                if grain < 9:
                    tone = "lnmn"[phase]
                cell.part("film", x, y, tone)
            elif kind == "swarm":
                if r > 770 or (grain > 19 and r > 270) or grain < 39:
                    cell.part("mist", x, y, "x" if grain < 20 else "y")
                if grain < 13:
                    cell.part("motes", x, y, "xzyq"[phase])
            elif 470 < r < 810 and grain > 25:
                cell.part("steam", x, y, "rsqt"[phase])

    centers = ((5, 14), (9, 8), (9, 19), (14, 24), (16, 5), (21, 21),
               (23, 9), (24, 16), (13, 12), (18, 16), (8, 24), (18, 26))
    for index, (x, y) in enumerate(centers):
        phase = (frame + index * 3) % 4
        if kind == "pool":
            art = ("n", "on\nnm", ".on.\nopnn\nnnmm\n.mm.", "n..n\n.mm.")
            cell.part("foam", x, y, art[phase])
        elif kind == "swarm":
            cell.part("wings", x + (0, 1, 2, 1)[phase], y + (0, -1, 0, 1)[phase],
                      ("z.x\n.q.", ".z\n.q", "x.z\n.q.", ".q\n.z")[phase])
        else:
            cell.part("vapor", x, y - phase, ("rr", "ut\nsr", ".t.\nusq\n.sr", ".s\nr.")[phase])
    return cell


def artwork():
    yield "suppressant", "icon", [suppressant()]
    for side in ("left", "right"):
        yield "suppressant", "inhand-" + side, hands(side == "left")
    for implant in (mycelium, dermis, muscle, membrane, heart, surge, clot, sense,
                    spines, tendril, transfusion, acid, shroud, boil):
        yield "implants", implant.__name__, [implant()]
    for effect in (barb, strand):
        yield "effects", effect.__name__, [effect()]
    for kind in ("pool", "swarm", "scald"):
        yield "effects", kind, [field(kind, phase) for phase in range(4)]
    for name, layer in gauge().items():
        yield "gauge", name, [layer]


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
        width, height = cells[0].size
        sheet = Image.new("RGBA", (width * count, height))
        for index, cell in enumerate(cells):
            sheet.paste(cell.flatten(), (index * width, 0))
        sheet.save(folder / (pack + ".rsi") / (name + ".png"))
    if specs:
        raise ValueError(f"Missing art for {list(specs)}")


if __name__ == "__main__":
    build(OUT)

"""Build the Chapters 1-5 manuscript from the Extended draft and the survey workbook.

Reads : output/PLMUN-Capstone-Chapters-1-3-Extended.docx, Downloads/Capstone.xlsx
Writes: output/PLMUN-Capstone-Manuscript-Chapters-1-5.docx
Re-run after adding real responses to the workbook; all Chapter 4-5 numbers are computed.
"""
import copy
import re
import sys
import urllib.request
from pathlib import Path
from xml.sax.saxutils import escape

import docx
from docx.oxml import OxmlElement, parse_xml
from docx.oxml.ns import qn
from docx.shared import Inches
from docx.table import _Row

sys.path.insert(0, str(Path(__file__).parent))
from manuscript_stats import band, stats  # noqa: E402

OUT_DIR = Path(__file__).parent
SRC = OUT_DIR / "PLMUN-Capstone-Chapters-1-3-Extended.docx"
DEST = OUT_DIR / "PLMUN-Capstone-Manuscript-Chapters-1-5.docx"
SHOTS = Path(r"C:\Others\Capstone\Capstone_web\assets\screenshots")
ASSETS = OUT_DIR / "manuscript-assets"
SITE = "https://plmun-ar-capstone.vercel.app/"
ACCESSED = "Dec. 9, 2026"

W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main"
FONT = '<w:rFonts w:ascii="Times New Roman" w:hAnsi="Times New Roman" w:cs="Times New Roman" w:eastAsia="Times New Roman"/>'

doc = docx.Document(str(SRC))
P = list(doc.paragraphs)
T = list(doc.tables)


# ---------------------------------------------------------------- helpers
def expect(i, prefix):
    got = P[i].text.strip()
    assert got.startswith(prefix), f"P{i} expected '{prefix}' got '{got[:60]}'"


def make_run(rpr, text):
    r = OxmlElement("w:r")
    if rpr is not None:
        r.append(copy.deepcopy(rpr))
    for k, part in enumerate(text.split("\t")):
        if k:
            r.append(OxmlElement("w:tab"))
        if part:
            t = OxmlElement("w:t")
            t.text = part
            t.set(qn("xml:space"), "preserve")
            r.append(t)
    return r


def set_text(p, text):
    p_el = p._p if hasattr(p, "_p") else p
    template = None
    for r in p_el.findall(qn("w:r")):
        if r.find(qn("w:t")) is not None:
            template = r.find(qn("w:rPr"))
            break
    if template is None:
        r0 = p_el.find(qn("w:r"))
        template = r0.find(qn("w:rPr")) if r0 is not None else None
    for r in list(p_el.findall(qn("w:r"))):
        if r.find(qn("w:t")) is not None or r.find(qn("w:tab")) is not None:
            p_el.remove(r)
    p_el.append(make_run(template, text))


def ptext(p_el):
    return "".join((t.text or "") for t in p_el.iter(qn("w:t")))


def replace_in_par(p, old, new):
    for t in p._p.iter(qn("w:t")):
        if t.text and old in t.text:
            t.text = t.text.replace(old, new)
            return
    full = p.text
    assert old in full, f"'{old[:50]}' not in paragraph '{full[:60]}'"
    set_text(p, full.replace(old, new))


def clone_after(anchor_el, template_p, text):
    new = copy.deepcopy(template_p._p)
    for a in list(new.attrib):
        if a.endswith("paraId") or a.endswith("textId"):
            del new.attrib[a]
    for tag in ("w:commentRangeStart", "w:commentRangeEnd"):
        for e in new.findall(qn(tag)):
            new.remove(e)
    for r in list(new.findall(qn("w:r"))):
        if r.find(qn("w:commentReference")) is not None:
            new.remove(r)
    anchor_el.addnext(new)
    set_text(new, text)
    return new


def run_xml(text, bold=False, italic=False, size=24):
    rpr = (f"<w:rPr>{FONT}{'<w:b/><w:bCs/>' if bold else ''}{'<w:i/><w:iCs/>' if italic else ''}"
           f'<w:sz w:val="{size}"/><w:szCs w:val="{size}"/></w:rPr>')
    parts = text.split("\t")
    body = ""
    for k, part in enumerate(parts):
        if k:
            body += "<w:tab/>"
        if part:
            body += f'<w:t xml:space="preserve">{escape(part)}</w:t>'
    return f"<w:r>{rpr}{body}</w:r>"


def par_el(segments, jc="both", line=480, first=0, left=0, hanging=0, before=0, after=0,
           keep_next=False, page_break=False, size=24):
    if isinstance(segments, str):
        segments = [(segments, False, False)]
    runs = "".join(run_xml(t, b, i, size) for t, b, i in segments)
    if page_break:
        runs = '<w:r><w:br w:type="page"/></w:r>'
    ind = f'<w:ind w:left="{left}" w:firstLine="{first}"/>' if not hanging else f'<w:ind w:left="{left}" w:hanging="{hanging}"/>'
    ppr = (f'<w:pPr>{"<w:keepNext/>" if keep_next else ""}'
           f'<w:spacing w:before="{before}" w:after="{after}" w:line="{line}" w:lineRule="auto"/>{ind}<w:jc w:val="{jc}"/></w:pPr>')
    return parse_xml(f'<w:p xmlns:w="{W}">{ppr}{runs}</w:p>')


class Cursor:
    def __init__(self, el):
        self.el = el

    def put(self, new_el):
        self.el.addnext(new_el)
        self.el = new_el
        return new_el


def chapter_title(cur, number, title):
    cur.put(par_el("", page_break=True, line=240))
    cur.put(par_el([(number, True, False)], jc="center", line=240, before=90))
    cur.put(par_el([(title, True, False)], jc="center", line=480, before=90))


def heading(cur, text):
    cur.put(par_el([(text, True, False)], jc="both", line=480, before=90, keep_next=True))


def subheading(cur, text):
    cur.put(par_el([(text, True, False)], jc="both", line=480, before=90, keep_next=True))


def module_heading(cur, label, desc):
    cur.put(par_el([(label, True, False), (" – " + desc, False, False)], jc="both", line=480, before=90, keep_next=True))


def body(cur, text):
    cur.put(par_el(text, first=720))


def bullet(cur, label, text, level=1):
    left = 720 if level == 1 else 1080
    cur.put(par_el([(label + "\t", False, False), (text, False, False)], left=left, hanging=360, line=360, after=60))


def numbered(cur, n, text):
    cur.put(par_el([(f"{n}.\t", False, False), (text, False, False)], left=720, hanging=360, line=360, after=60))


def caption_fig(cur, text):
    cur.put(par_el(text, jc="center", line=480, size=24))


def caption_tbl(cur, text):
    cur.put(par_el(text, jc="center", line=240, after=200, keep_next=True, left=142))


def picture_row(cur, paths, height=3.3, width=None):
    para = doc.add_paragraph()
    para.alignment = 1
    pf = para.paragraph_format
    pf.space_after = 0
    pf.line_spacing = 1.0
    for k, p in enumerate(paths):
        run = para.add_run()
        if width:
            run.add_picture(str(p), width=Inches(width))
        else:
            run.add_picture(str(p), height=Inches(height))
        if k < len(paths) - 1:
            para.add_run("  ")
    cur.put(para._p)


def make_table(cur, header, rows, widths, aligns=None, bold_rows=()):
    ncols = len(header)
    aligns = aligns or ["left"] * ncols
    tbl = doc.add_table(rows=0, cols=ncols)._tbl
    pr = tbl.find(qn("w:tblPr"))
    for child in list(pr):
        pr.remove(child)
    pr.append(parse_xml(f'<w:tblW xmlns:w="{W}" w:type="dxa" w:w="{sum(widths)}"/>'))
    pr.append(parse_xml(f'<w:jc xmlns:w="{W}" w:val="center"/>'))
    borders = "".join(f'<w:{s} w:val="single" w:sz="4" w:color="A8A8A8"/>' for s in ("top", "left", "bottom", "right", "insideH", "insideV"))
    pr.append(parse_xml(f'<w:tblBorders xmlns:w="{W}">{borders}</w:tblBorders>'))
    pr.append(parse_xml(f'<w:tblLayout xmlns:w="{W}" w:type="fixed"/>'))
    grid = tbl.find(qn("w:tblGrid"))
    for g in list(grid):
        grid.remove(g)
    for w_ in widths:
        grid.append(parse_xml(f'<w:gridCol xmlns:w="{W}" w:w="{w_}"/>'))

    def add_row(cells, is_header=False, bold=False):
        trpr = "<w:trPr><w:cantSplit/>" + ("<w:tblHeader/>" if is_header else "") + "</w:trPr>"
        tcs = ""
        for k, c in enumerate(cells):
            shade = '<w:shd w:val="clear" w:color="auto" w:fill="F2F2F2"/>' if is_header else ""
            runs = run_xml(str(c), bold=is_header or bold, size=22)
            tcs += (f'<w:tc><w:tcPr><w:tcW w:w="{widths[k]}" w:type="dxa"/>{shade}</w:tcPr>'
                    f'<w:p><w:pPr><w:spacing w:before="0" w:after="80" w:line="264" w:lineRule="auto"/>'
                    f'<w:jc w:val="{"center" if (is_header and aligns[k] != "left") else aligns[k]}"/></w:pPr>{runs}</w:p></w:tc>')
        tbl.append(parse_xml(f'<w:tr xmlns:w="{W}">{trpr}{tcs}</w:tr>'))

    add_row(header, is_header=True)
    for i, r in enumerate(rows):
        add_row(r, bold=i in bold_rows)
    cur.put(tbl)
    cur.put(par_el("", line=240, after=120))


def append_table_row(table, texts, template_idx=1):
    tr = copy.deepcopy(table.rows[template_idx]._tr)
    table._tbl.append(tr)
    row = _Row(tr, table)
    for cell, txt in zip(row.cells, texts):
        paras = cell.paragraphs
        set_text(paras[0], txt)
        for extra in paras[1:]:
            extra._p.getparent().remove(extra._p)


# ---------------------------------------------------------------- 1. tense, web version, scope
expect(40, "MAY 2026")
set_text(P[40], "DECEMBER 2026")

expect(48, "According to this study [1]")
replace_in_par(P[48], "it will cost them", "it costs them")
expect(50, "Some traditional methods")
replace_in_par(P[50], "may not function accurately. Consequently", "may not function accurately [2]. Consequently")
replace_in_par(P[50], "arrive late in classes [2].", "arrive late in classes.")
expect(51, "With the advancement")
set_text(P[51], "With the advancement of mobile technology, the utilization of Augmented Reality (AR) has become more accessible, "
         "allowing users to receive interactive and real-time navigation through the smartphone's camera, which uses image tracking "
         "to give virtual directions. In a similar study, an ARCore-based campus navigation system presented 3D information in real "
         "scenes and used a visual-inertial algorithm to locate the device and generate maps in real time on the mobile device [2].")
expect(53, "The problem of indoor navigation")
replace_in_par(P[53], "will enable students", "enables students")
expect(55, "To address these challenges")
replace_in_par(P[55], "the researchers proposed the", "the researchers developed the")
set_text(P[55], P[55].text.rstrip() + " The study also produced a companion documentation website, deployed online at " + SITE +
         ", which serves as the web version of the project documentation. It is where users download the Android application and "
         "read the user manual and documentation of the mobile application.")

expect(57, "The goal of this research")
set_text(P[57], "\tThe goal of this research was to design and develop a marker-based augmented reality mobile application capable of "
         "providing indoor navigation and routing assistance using image tracking and AR Foundation. The objective was to aid incoming "
         "students, visitors, and other users of Pamantasan ng Lungsod ng Muntinlupa in navigating the facilities of the university "
         "building more effectively. In particular, the objective was to develop an interactive and intuitive navigation system that "
         "enables users to access real-time guidance with the aid of augmented reality.")
expect(59, "The proposed system would be")
set_text(P[59], "The developed system is a mobile application designed to ease navigation in the interior of university grounds. It allows "
         "users to select a destination room, including classrooms, offices, laboratories and libraries, among other destinations. "
         "The system provides route guidance based on augmented reality technology. A companion documentation website serves as its "
         "web version, where users download the application and read its user manual.")
expect(62, "The application allows users to search")
expect(61, "Lu et al. [2]")
set_text(P[61], "Lu et al. [2] describe an ARCore-based augmented reality campus navigation system that presents 3D information in real "
         "scenes. Their study addresses the limits of route planning in existing campus navigation systems, which could not process "
         "indoor and outdoor localization information at the same time.")
expect(63, "Maurya and Tripathi [4]")
set_text(P[63], "Jana and Chattopadhyay [4] describe an event-driven university campus navigation system on the Android platform.")
web_p1 = clone_after(P[62]._p, P[62], "The study also includes a web version of the project documentation. It is a static documentation website deployed "
                     "online at " + SITE + ". The website is where users download the Android application. It also hosts the user manual and "
                     "the documentation of the mobile application, including how to install the application, find a room, preview a floor "
                     "map, scan a floor marker, follow an AR route and troubleshoot common issues. The website presents the study title, the "
                     "research team and the system design of the application. When a printed marker encodes the website link, a regular "
                     "phone camera can open the site.")
expect(66, "The students will be")
replace_in_par(P[66], "The students will be the main beneficiaries", "The students are the main beneficiaries")
replace_in_par(P[66], "The proposed system can enable users", "The developed system enables users")
expect(70, "The university administration")
replace_in_par(P[70], "benefit from the proposed system", "benefit from the developed system")
replace_in_par(P[70], "The proposed system may also help", "The developed system may also help")
expect(72, "Researchers in the future")
replace_in_par(P[72], "There is much that the methodologies and technology employed in this study will be able to offer researchers in the field of AR in educational institutions.",
               "The methodologies and technology employed in this study can offer much to researchers in the field of AR in educational institutions.")
expect(78, "The proposed system aims")
set_text(P[78], "\tThe study aimed to address the identified gaps and existing problems of the institution through the development and "
         "implementation of a marker-based augmented reality mobile application for indoor navigation, guided by the following objectives.")
expect(81, "The general objective")
set_text(P[81], "\tThe general objective of this study was to design and develop a Marker-Based Augmented Reality Mobile Application for Indoor "
         "Navigation and Route Guidance using Image Tracking and AR Foundation for Pamantasan ng Lungsod ng Muntinlupa. The research aimed to "
         "create a navigation system that is interactive and friendly enough for incoming students, visitors and university employees to "
         "reach designated classrooms, offices, laboratories and other mapped facilities in the main building. It also aimed to enhance "
         "campus navigation by applying augmented reality to provide visual navigation through smartphones.")
expect(83, "Specific objectives")
set_text(P[83], "The specific objectives of the study were:")
expect(91, "To implement")
clone_after(P[91]._p, P[91], "To publish a documentation website, deployed at " + SITE + ", where users can download the Android application "
            "and read its user manual and documentation.")
expect(94, "The focus of the study")
set_text(P[94], "The study focused on the development of a Marker-Based Augmented Reality Mobile Application for Indoor Navigation and Route "
         "Guidance with Image Tracking and AR Foundation for Pamantasan ng Lungsod ng Muntinlupa. The developed system provides assistance "
         "to students, visitors, faculty and other university staff with navigation and route guidance within selected premises of the "
         "university using augmented reality technology.")
expect(98, "The application supports public indoor wayfinding")
clone_after(P[98]._p, P[98], "The documentation website is a static website. It has no user accounts, backend or database. It covers the "
            "download of the Android application, the user manual and the system documentation. It does not provide navigation functions "
            "of its own, and the application does not depend on it to calculate routes.")
expect(99, "The planned implementation period")
set_text(P[99], "The study was implemented during the first semester of academic year 2026–2027.")
expect(104, "Application coverage")
set_text(P[104], "Application coverage and evaluation coverage were treated separately. The Unity project contains models and marker "
         "associations for four floors. The testing procedure in Chapter III defined what to observe for a given route, and Chapter IV "
         "reports the evaluation results. Claims about success rates or overall alignment depend on formal field observations, and the "
         "questionnaire results describe user perceptions rather than measured positional error.")

# ---------------------------------------------------------------- 2. Chapter II
expect(111, "Unity AI Navigation represents")
clone_after(P[111]._p, P[111], "The documentation website is separate from the Android application. It is a static site built with HTML, CSS "
            "and JavaScript and deployed on Vercel [49]. It serves as the web version of the project documentation, hosts the user manual "
            "and the download page of the Android application, and is available online at " + SITE + ".")
expect(118, "The team uses Unity")
replace_in_par(P[118], "The team uses Unity", "The team used Unity")
append_table_row(T[0], ["Documentation website", "HTML, CSS, JavaScript on Vercel",
                        "Web version of the documentation: application download, user manual and system documentation"])
expect(126, "With the rising popularity")
replace_in_par(P[126], "especially for the students [8] [9].", "especially for the students [8], [9]. A meta-analysis of AR programs for education and training [14] likewise reviewed their effects.")
expect(132, "In augmented reality, marker detection")
replace_in_par(P[132], "belong to the same category [14].", "belong to the same category [6].")
expect(148, "According to [15]")
set_text(P[148], "According to [15], many studies have focused on small-scale usability assessments of indoor AR navigation systems. This "
         "highlights the need for validation in real-world settings such as university campuses. That study presented a mobile AR "
         "navigation system for a university building that uses spatial anchors and QR code initialization and works with ARCore and ARKit. "
         "It was tested with 256 students using the System Usability Scale and the Technology Acceptance Model. The results showed "
         "significant correlations between intuitive design and usability scores, and between perceived usefulness and the intention to "
         "reuse the application.")
expect(151, "ARBIN")
set_text(P[151], "ARBIN, an augmented reality-based indoor navigation system, has four modules: indoor positioning, route planning, AR 3D "
         "model placement and motion tracking. The user chooses a destination, which is sent to the route planning module to determine "
         "the route. The indoor positioning module continuously updates the user’s location based on BLE messages. When the user reaches "
         "a waypoint, the route planning module sends a message to the 3D AR placement module, which relies on motion tracking to obtain "
         "the direction and pitch of the smartphone from the inertial measurement unit. Based on this information, the placement module "
         "overlays 3D arrow models, such as left or right, on the real-world image [16].")
expect(153, "A similar study implemented")
set_text(P[153], "A similar study by Putra et al. [17] addressed the limits of GPS-based indoor navigation and of marker-based approaches, "
         "which require extensive manual mapping. They proposed node-based mapping, in which users dynamically place nodes to define "
         "walkable paths. Their system uses NavMesh and the A* algorithm for pathfinding and is integrated with ARCore for real-time AR guidance.")
expect(157, "According to [18]")
set_text(P[157], "Unity is a popular game development engine that can also be used to develop Augmented Reality (AR) applications. It "
         "provides tools for creating and manipulating 3D content that can be used to build realistic indoor environments. Nendya et al. [18] "
         "implemented AR indoor navigation using NavMesh on the Unity AR Foundation framework, with a university building floor as the case "
         "study. NavMesh is a data structure that represents the navigable surfaces of a three-dimensional environment and supports "
         "movement and pathfinding in that space.")
expect(161, "In several studies")
set_text(P[161], "In several studies, printed markers have been used to start indoor navigation. Martin et al. [19] and Alkady et al. [20] "
         "describe systems in which visual markers placed in a building are scanned with a smartphone, after which arrows displayed on "
         "the screen lead the user to a chosen destination that the user may change along the way. Ruan and Jeong [23] describe an AR "
         "system that uses a QR code as its marker on an Android smartphone. These systems rely on AR development platforms such as "
         "ARCore on Android and ARKit on iOS, which track the position and orientation of a smartphone relative to the physical world [15], [21]. "
         "Hořejší et al. [21] tested a Unity application built with ARCore, AR Foundation and ZXing in a warehouse and reported an 83% "
         "success rate in reaching the target with an average accuracy of 0.48 m.")
expect(164, "According to [25]")
set_text(P[164], "\tVerma et al. [22] developed an indoor navigation application with Unity 3D that uses augmented reality to assist people "
         "in complex buildings. A cloud content management platform allows the building administrator to modify and manage the navigation "
         "path. Technical evaluations were performed in a hospital building, and the authors report that the AR application provided a "
         "better interface and experience than traditional 2D and paper maps.")
expect(168, "AR enables the superimposition")
replace_in_par(P[168], "From the study of [27], the AR Foundation created by Unity, is used for the development of AR in mobile devices using the API’s ARCore and ARkit.",
               "According to Unity’s documentation [27], AR Foundation, created by Unity, is used for the development of AR in mobile devices using the APIs of ARCore and ARKit.")
expect(172, "Contrary to the previous studies")
set_text(P[172], "\tContrary to previous studies that developed AR indoor systems using a 2D floor plan, Zhang et al. [28] introduce a Building "
         "Information Model (BIM) integrated with augmented reality for an indoor navigation system for pedestrians on smartphones. BIM "
         "technology offers a detailed digital representation of complex buildings. It contains geometric information, such as the shapes, "
         "sizes and positions of hallways, and semantic information that describes what each object is.")
expect(174, "Previous studies and systems portray")
set_text(P[174], P[174].text.rstrip() + " Lee and Neeson [24] likewise compared handheld monoscopic and head-mounted stereoscopic optical "
         "see-through AR navigational aids in a complex building.")
expect(176, "Human Computer Interaction")
set_text(P[176], "\tHuman Computer Interaction (HCI) has also been applied to AR indoor navigation, as in VisiMark [30]. VisiMark is an AR "
         "interface that supports landmark perception for people with low vision (PLV) by providing overviews of space structures and "
         "in-situ landmark augmentations. In an evaluation with 16 PLV, it enabled users to perceive landmarks they preferred but could "
         "not easily perceive before, and it changed their landmark selection from only visually salient objects to more meaningful "
         "cognitive landmarks.")
expect(178, "Augmented reality indoor navigation is not restricted")
set_text(P[178], "\tAugmented reality indoor navigation is not restricted to university campuses and small buildings. Wayfinding in "
         "hospitals and other complex buildings is difficult. Drewlow et al. [31] implemented an iOS and Android prototype that uses "
         "augmented reality to position and guide users within an area of 690 m². In a usability test, 8 of 12 users preferred the app over a map or verbal directions.")
expect(180, "Different navigation methods")
replace_in_par(P[180], "[32] [33]", "[25], [32], [33]")
expect(184, "The evaluation considers")
replace_in_par(P[184], "The evaluation considers", "The evaluation considered")
replace_in_par(P[184], "The questionnaires in Chapter III capture the last type of evidence and include items that ask about alignment and height as experienced by the user.",
               "The questionnaires in Chapter III captured the last type of evidence.")
append_table_row(T[2], ["APK (Android Package)", "The file format used to distribute and install an Android application."])
append_table_row(T[2], ["Documentation website", "The static website at " + SITE + " where users download the application and read its user manual and documentation."])
append_table_row(T[2], ["Vercel", "A cloud platform used to deploy and host the documentation website."])
append_table_row(T[2], ["HARUS (Handheld Augmented Reality Usability Scale)", "A questionnaire that measures the manipulability and comprehensibility of handheld AR applications."])
append_table_row(T[2], ["ISO/IEC 25010", "An international standard that defines a product quality model for software."])

# ---------------------------------------------------------------- 3. Chapter III
expect(222, "The Evaluation/Feedback block")
expect(220, "The process covers")
replace_in_par(P[220], "The evaluation uses separate", "The evaluation used separate")
expect(255, "Figure 10.")
replace_in_par(P[255], "of the proposed system", "of the system")
expect(258, "To ensure both")
set_text(P[258], "\tTo ensure both structural and technical adaptability, a Hybrid Agile-Prototyping model was selected as the system’s SDLC. "
         "This cycle combines the rigid boundaries of waterfall with the flexible, recurring loops of Agile. The phases followed a linear "
         "frame that progressed from requirements gathering to final deployment, while allowing system adjustments within the fixed "
         "milestone boundaries.")
expect(262, "The requirements phase")
replace_in_par(P[262], "the proposed system’s features", "the system’s features")
expect(264, "The researchers will conduct")
set_text(P[264], "The researchers conducted a cycle of trial and error on developing, testing and adjusting the system, based on the review and "
         "results of the Alpha and Beta tests. The researchers used the test findings to identify defects, refine the prototype and check "
         "whether the intended functions worked under the tested conditions.")
expect(265, "The deployment phase will")
set_text(P[265], "The deployment phase was conducted at Pamantasan ng Lungsod ng Muntinlupa, and the main users were the students enrolled "
         "within the time frame of the deployment phase. Questionnaires were given to users immediately after the testing to gather their "
         "evaluation of the system.")
expect(267, "Analysis will be conducted")
set_text(P[267], "Analysis was conducted after the deployment phase, covering all of the users’ and respondents’ evaluations of the system, "
         "to discuss the results. This phase was handled by the researchers.")
expect(288, "The study is planned")
set_text(P[288], "The study was conducted at Pamantasan ng Lungsod ng Muntinlupa during the first semester of academic year 2026–2027. "
         "The primary beneficiaries are the enrolled students of the institution.")
expect(270, "The development sequence")
set_text(P[270], "Room selection comes before scanning. In the first version, the user had to scan a floor marker before choosing a room. "
         "The final version loads the room list from the floor models when the application opens, so users can pick a room, see its "
         "floor and preview the map before they find a marker. The same selected room is then used for the AR directions.")
expect(271, "The floor placement was refined")
set_text(P[271], "Floor placement was made more stable. During testing, the walls and the route line sometimes looked misaligned, especially "
         "far from the marker. To keep the floor model steady, the application places the whole floor once, attaches it to an AR anchor "
         "and keeps it upright. Alignment can still vary farther from the marker, so testing should check both near and far points.")
expect(272, "The scan guide was also iterated")
set_text(P[272], "The scan guide was tuned. A very strict guide made scanning hard, while a loose one accepted poorly framed views. The final "
         "guide checks that the marker is inside the frame and waits for a short, stable reading before placing the floor, so ordinary "
         "hand movement is allowed.")
expect(273, "The map had a similar")
set_text(P[273], "The map is a separate, simplified copy of the floor. This keeps labels and walls easy to read without moving the room "
         "targets used in AR. When a room is renamed or moved, the map must be refreshed and checked.")
expect(290, "The study uses non-probability")
set_text(P[290], "The study used non-probability purposive sampling to select participants relevant to the evaluation. Testing included alpha "
         "and beta testing. The evaluation used three instruments. Actual users evaluated the mobile application through a questionnaire "
         "adapted from the ISO/IEC 25010:2023 Product Quality Model [35]. IT experts used a separate questionnaire based on the same model. "
         "Actual users also completed an adapted Handheld Augmented Reality Usability Scale after using the AR navigation functions [34].")
expect(291, "The hands-on task")
set_text(P[291], "The hands-on task consisted of selecting a destination, identifying its floor, viewing the floor map, scanning the installed "
         "marker on the indicated floor and following the displayed AR route. Actual users rated the functions they experienced. IT experts "
         "assessed applicable indicators through professional inspection or testing. The actual-user form covered functional suitability, "
         "performance efficiency, compatibility, interaction capability, reliability and security from the user’s perspective. The "
         "IT-expert form covered these six characteristics and also included maintainability, flexibility and safety.")
expect(292, "Both product-quality forms")
set_text(P[292], "Both product-quality forms used ratings from 1 (Poor) to 5 (Excellent) and provided a Not Applicable (N/A) option. A "
         "respondent could use N/A when an indicator was outside the application’s scope or could not reasonably be assessed. For example, "
         "the application provides public access without individual user accounts, so account-based sign-in and role restrictions do not "
         "apply. For each respondent group, the researchers calculated each characteristic mean from valid ratings and the overall mean "
         "from all valid indicator ratings. N/A responses carried no numerical value. A characteristic with no valid ratings would be "
         "reported as N/A.")
expect(293, "The adapted HARUS questionnaire")
set_text(P[293], "The adapted HARUS questionnaire assessed two aspects of the handheld AR experience. Manipulability concerns how easily "
         "the user can hold and control the phone while navigating. Comprehensibility concerns how easily the user can understand the "
         "information displayed. Actual users rated 16 statements on a seven-point scale from 1 (Strongly Disagree) to 7 (Strongly Agree). "
         "Items 1–8 addressed manipulability and items 9–16 addressed comprehensibility.")
expect(294, "For the adapted HARUS core")
set_text(P[294], "For the adapted HARUS, each odd-numbered item (a negatively worded statement) contributed 7 minus the response, and each "
         "even-numbered item (a positively worded statement) contributed the response minus 1. Each eight-item dimension score was the "
         "sum of its converted responses divided by 48 and multiplied by 100. The overall score was the sum of all 16 converted responses "
         "divided by 96 and multiplied by 100. An overall score required 16 valid responses. Higher scores indicate better perceived "
         "handheld AR usability. The researchers report these scores separately from the product-quality ratings. Measuring physical "
         "alignment error in metres would require a separate measurement procedure, which the questionnaire did not provide.")
expect(295, "Participants, observations")
expect(296, "Purposive sampling selects")
expect(296, "Purposive sampling selects")
replace_in_par(P[296], "Participant counts and distribution, the actual dates and the floors exercised are recorded from the completed sessions.",
               "The number and distribution of respondents are reported in Chapter IV.")
expect(298, "After the task")
set_text(P[298], "After the task, the actual user rated the product-quality items and completed the adapted HARUS. The expert form was "
         "supported by both task experience and technical inspection. A person who used only the map can evaluate the applicable "
         "controls and map functions, but a score meant to represent the full handheld AR task requires exposure to its AR portion. A "
         "questionnaire response about route alignment reports the participant’s experience. Alignment distances would require a "
         "defined physical reference, a unit and a repeatable measurement procedure.")
t5 = T[6]
assert t5.rows[5].cells[0].text.startswith("Navigation-specific"), t5.rows[5].cells[0].text
t5._tbl.remove(t5.rows[5]._tr)
expect(303, "Table 6.")
replace_in_par(P[303], "Proposed functional verification scenarios", "Functional verification scenarios")
expect(308, "The six supplementary items")
set_text(P[308], "Comments and technical observations identify where a behavior happened. Together with the questionnaire results, they "
         "provide the evidence needed to decide whether a revision belongs to the interface, the marker installation, the placement or "
         "the baked geometry.")
expect(310, "This section presents")
set_text(P[310], "\tThis section presents the implementation plan for the system. The time frames in Table 8 guided the implementation, "
         "and the flexibility of the SDLC allowed adjustments to the phases based on test results.")
expect(312, "Table 8.")
set_text(P[312], "Table 8. Implementation Plan for the System")
t8 = T[9]
for row in t8.rows:
    if row.cells[0].text.startswith("Deployment"):
        cell = row.cells[1]
        set_text(cell.paragraphs[0], cell.text.strip() + " Publish the documentation website at " + SITE +
                 " where users download the application and read the user manual.")
expect(327, "The project provides a documentation site")
set_text(P[327], "The project provides a documentation website as the web version of the application’s documentation. It is deployed "
         "online at " + SITE + " and is where users download the Android application and read its user manual. When a printed marker "
         "encodes the website link, a regular phone camera can open the site, while inside the application the same kind of printed "
         "pattern is used for image tracking. The website provides instructions independently of the AR session. The navigation "
         "controller resolves rooms from assets in the application and calculates routes on the device. The build used for testing is "
         "identified in the trial record, independently of the guide or download page.")

expect(243, "Miniaturized map")
anchor = T[5]._tbl  # Table 4, last element before DESIGN OF SYSTEM PROCESS
cur = Cursor(anchor)
subheading(cur, "Web documentation version and application distribution")
body(cur, "The application is accompanied by a web version of its documentation. The documentation website is a static site written in "
          "HTML, CSS and JavaScript and deployed on Vercel [49] at " + SITE + ". It has no backend or database. Because the room catalog, "
          "floor models and routing data are inside the Android application, the website does not take part in navigation. It serves "
          "three purposes: it is where users download the Android application, it contains the user manual of the mobile application, "
          "and it holds the system documentation, including the study title, the team, the tools used and the system design.")
body(cur, "The website has a home page and a download page. The home page contains the project overview, a preview of the Android "
          "application and guides for getting started, finding a room and opening its map, scanning a floor marker, following an AR "
          "route, privacy and safety, troubleshooting and system design. The download page lists the device requirements, the "
          "installation steps for the release APK and a link to the getting-started guide. Visitors can search the manual, filter "
          "topics, enlarge screenshots taken from the Android application and copy links to sections.")
body(cur, "The distribution flow begins with the website. A user opens the site on an Android phone, downloads the APK from the download "
          "page, opens the file and follows the Android installation prompts. Android may ask for permission to install from the app that "
          "opened the file, and the instructions advise turning that permission off after installation. The user then follows the "
          "getting-started guide, which explains the Privacy & Safety notice, room selection, the map preview and marker scanning. "
          "Because the application is not distributed through an app store, the website also states the device requirements: an Android "
          "phone that supports ARCore, Google Play Services for AR and camera permission [37]. A phone camera can also open the website "
          "when a printed marker encodes its link.")

# ---------------------------------------------------------------- 4. Chapters 4 and 5
S = stats()
au, it_, hs = S["au_ind"], S["it_ind"], S["hs"]
AUN, ITN, HSN = S["au_n"], S["it_n"], S["hs_n"]


def f2(x):
    return f"{x:.2f}"


def pct(n, d):
    return f"{n / d * 100:.1f}%"


def ext(name, ind):
    return f2(ind[name]["mean"])


AU_MEANING = {
    "Functional Suitability": "the application provides the functions needed, produces correct and accurate results, and offers functions appropriate for their tasks",
    "Performance Efficiency": "the application responds within an acceptable time, performs its operations without unnecessary delay and works efficiently during normal use",
    "Compatibility": "the application works properly on their device, works alongside other applications and shares information correctly with the systems it connects to",
    "Interaction Capability": "the screens, menus and navigation are clear, the application is easy to learn, and it gives clear instructions, messages and feedback",
    "Reliability": "the application is available when needed, performs consistently without frequent errors and handles errors in a way that lets users continue",
    "Security": "the application protects the personal or confidential information they provide or access",
}
IT_MEANING = {
    "Functional Suitability": "the implemented functions cover the intended user requirements, produce accurate results for the tested use cases and facilitate the users’ tasks",
    "Performance Efficiency": "response and processing times, resource use and performance under the expected workload are appropriate for the intended operating conditions",
    "Compatibility": "the system can share its intended data, co-exists with other applications in the target environment and interoperates with the external services and devices it requires",
    "Interaction Capability": "the interface presents information and navigation consistently and clearly, supports learning through instructions and feedback, and suits the intended user groups",
    "Reliability": "the system is available during intended operating periods, operates consistently under specified conditions and can recover appropriately after interruptions",
    "Security": "the system protects its data and provides security measures appropriate to its scope, which is a public application without user accounts or a backend",
    "Maintainability": "the system is modular, its design and documentation support analysis of defects, and it can be modified and tested efficiently",
    "Flexibility": "the system can be adapted to changes, can accommodate foreseeable growth and can be installed or transferred to its intended environments through a manageable process",
    "Safety": "the system identifies and handles relevant hazardous conditions, provides appropriate warnings and does not introduce unacceptable risk within its intended context",
}


def hi_lo(ind):
    names = sorted(ind, key=lambda k: ind[k]["mean"])
    return names[-1], names[0]


au_hi, au_lo = hi_lo(au)
it_hi, it_lo = hi_lo(it_)

# locate the REFERENCES heading and insert before it
ref_idx = next(i for i, p in enumerate(P) if p.text.strip() == "REFERENCES")
ref_head = P[ref_idx]
cur = Cursor(ref_head._p.getprevious())

chapter_title(cur, "CHAPTER IV", "RESULTS AND DISCUSSIONS")
body(cur, "This chapter presents the results of the study, highlighting the functionality, usability and effectiveness of the developed "
          "PLMUN AR Indoor Navigation mobile application and its web documentation version. It describes the application and its "
          "modules, its capabilities and limitations, the functions demonstrated during testing, and the results of the evaluation by "
          "actual users and IT experts. The chapter also presents the key findings and their implications for indoor wayfinding at "
          "Pamantasan ng Lungsod ng Muntinlupa.")

heading(cur, "PROJECT DESCRIPTION")
body(cur, "PLMUN AR Indoor Navigation is an Android mobile application that helps students, faculty, staff and visitors find rooms and "
          "facilities in the main building of Pamantasan ng Lungsod ng Muntinlupa. The researchers developed a marker-based augmented "
          "reality application in which users select a destination room, preview its location on a floor map, and follow an AR route "
          "line after scanning the printed floor marker. The application covers designated rooms on the second to fifth floors. Each "
          "floor has its own room targets, walkable area and minimap.")
body(cur, "The application has one type of user, the general public, which includes students, parents, employees and visitors. It has "
          "no login, user accounts or roles. All users have the same functions: room search, map preview, marker scanning, AR route "
          "guidance and the Privacy & Safety controls. Floor data, marker images and routing run on the device, so the application needs "
          "no backend or database.")
body(cur, "The application was developed using Unity 6000.6.0f1 and C#. AR Foundation 6.6.2 and the ARCore XR Plugin 6.6.2 provide image "
          "tracking and anchoring. Unity AI Navigation 2.0.14 provides NavMesh pathfinding, a LineRenderer draws the route, and Unity UI "
          "with TextMesh Pro provides the interface. The application targets Android API 26 and above on ARM64 devices and is built with IL2CPP.")
body(cur, "The study also produced the web version of the documentation. It is a static website built with HTML, CSS and JavaScript and "
          "deployed on Vercel [49] at " + SITE + ". Users download the Android application from the website and read the user manual and "
          "the documentation of the mobile application there. The website needs no login or database.")

heading(cur, "PROJECT STRUCTURE")
body(cur, "The application and its documentation website consist of the following modules: room selection, destination dialog and map "
          "preview, marker scan guide, AR route guidance and minimap, privacy and safety, and the documentation website.")

module_heading(cur, "a.  Room Selection", "this module allows users to find a destination by choosing a room from the dropdown or typing the first part of its name or number.")
picture_row(cur, [SHOTS / "main-navigation.jpg", SHOTS / "room-dropdown.jpg"], height=3.3)
caption_fig(cur, "Figure 16. Main navigation screen and room dropdown. Source: project development captures.")
bullet(cur, "●", "Room Selection module", 1)
bullet(cur, "o", "In the figures above, users open the dropdown and pick a room from the destination list.", 2)
bullet(cur, "o", "Typing a prefix, such as 22 or CR, shows suggestions that include the floor of each room.", 2)
bullet(cur, "o", "Rooms with the same name on different floors stay separate, so users choose the floor they need.", 2)

module_heading(cur, "b.  Destination Dialog and Map Preview", "this module confirms the selected room and lets users preview it before scanning.")
picture_row(cur, [SHOTS / "room-222-dialog.jpg", SHOTS / "expanded-floor-map.jpg"], height=3.3)
caption_fig(cur, "Figure 17. Destination dialog and expanded floor map. Source: project development captures.")
bullet(cur, "●", "Destination Dialog and Map Preview module", 1)
bullet(cur, "o", "The dialog repeats the selected room and its floor and offers a map preview or AR directions.", 2)
bullet(cur, "o", "The map preview marks the room on the labeled floor map and works without camera access or a marker scan.", 2)
bullet(cur, "o", "The expanded map can be panned, zoomed and centered on the user.", 2)

module_heading(cur, "c.  Marker Scan Guide", "this module guides users in scanning the installed floor marker.")
picture_row(cur, [SHOTS / "floor-marker-scan-guide.jpg", SHOTS / "printed-marker-test.jpg"], height=3.3)
caption_fig(cur, "Figure 18. Scan guide and printed-marker test. Source: project development captures.")
bullet(cur, "●", "Marker Scan Guide module", 1)
bullet(cur, "o", "After the user chooses AR directions and allows camera access, the guide shows where to place the whole marker.", 2)
bullet(cur, "o", "The application waits for a stable pose before it places the floor model at the authored marker origin.", 2)
bullet(cur, "o", "For the third to fifth floors, the selected room decides which floor layout is placed.", 2)

module_heading(cur, "d.  AR Route Guidance and Minimap", "this module displays the route to the selected room.")
picture_row(cur, [SHOTS / "active-ar-route.jpg", SHOTS / "ar-route-in-the-hallway.jpg"], height=3.3)
caption_fig(cur, "Figure 19. AR route display and hallway guidance. Source: project development captures.")
bullet(cur, "●", "AR Route Guidance and Minimap module", 1)
bullet(cur, "o", "The application calculates the route on the floor’s baked NavMesh and draws it with a LineRenderer in the camera view.", 2)
bullet(cur, "o", "Modeled walls can hide parts of the line, and the minimap shows the user’s position and route.", 2)
bullet(cur, "o", "Users can select another room on the active floor without scanning again. Routes cover one floor at a time.", 2)

module_heading(cur, "e.  Privacy and Safety", "this module controls camera use and warns users about mapped hazards.")
bullet(cur, "●", "Privacy and Safety module", 1)
bullet(cur, "o", "A notice explains why the camera is needed. Users can choose Map only to keep the camera off and still use the maps.", 2)
bullet(cur, "o", "The camera is suspended when the application loses focus or goes to the background.", 2)
bullet(cur, "o", "Warnings appear near confirmed, mapped hazards on the route, such as a change in floor level. They do not detect live obstacles.", 2)

module_heading(cur, "f.  Documentation Website (Web Version)", "this module is the online home of the application’s documentation and download.")
picture_row(cur, [ASSETS / "web-home.png"], width=5.6)
caption_fig(cur, "Figure 20. Home page of the documentation website at " + SITE + ".")
bullet(cur, "●", "Documentation Website module", 1)
bullet(cur, "o", "The website is deployed online and is where users download the Android application.", 2)
bullet(cur, "o", "The user manual covers installation, finding a room, previewing a floor, scanning a marker, following a route, privacy and safety, and troubleshooting.", 2)
bullet(cur, "o", "The site also holds the system design, the study title and the research team. Visitors can search the manual and enlarge screenshots.", 2)

heading(cur, "PROJECT CAPABILITIES AND LIMITATION")
body(cur, "The study “Development of a Marker-Based Augmented Reality Mobile Application for Indoor Navigation and Route Guidance with Image "
          "Tracking and AR Foundation” was undertaken to help students, staff and visitors find rooms in the PLMUN main building. Its "
          "specific objectives were to recognize marker images, provide real-time AR route guidance, provide destination data and "
          "navigation support indoors, and evaluate the quality of the application. The capabilities and limitations of the system are "
          "presented in this section.")
subheading(cur, "Project Capabilities")
body(cur, "The following are the system’s capabilities:")
CAPS = [
    "The application runs on Android phones that support ARCore, from Android API 26.",
    "The application lists the designated rooms on the second to fifth floors and shows prefix suggestions with floor information.",
    "The application previews a selected room on a labeled floor map without camera access or marker scanning.",
    "The application recognizes the registered floor marker images through AR Foundation image tracking.",
    "The application guides the user in framing the marker with an on-screen scan guide.",
    "The application places the floor model at the authored marker origin and holds it with an AR anchor.",
    "The application calculates a route on the floor’s baked NavMesh and shows it as a route line in the camera view.",
    "The application hides parts of the route behind modeled walls.",
    "The application lets users select another room on the active floor without scanning again.",
    "The application shows the user’s position and route on a minimap that can be expanded, panned and zoomed.",
    "The application warns users about mapped hazards near the route, such as a change in floor level.",
    "The application provides a Privacy & Safety notice and a Map only mode that keeps the camera off.",
    "The documentation website provides the application download, the user manual and the system documentation online.",
    "The documentation website can be searched, and its screenshots can be enlarged.",
]
for n, c in enumerate(CAPS, 1):
    numbered(cur, n, c)
subheading(cur, "Project Limitations")
body(cur, "The following are the system’s limitations:")
LIMS = [
    "The application runs only on Android phones that support ARCore and have Google Play Services for AR. It does not support iOS.",
    "Routes cover one floor at a time. Users reach another floor by the building’s stairs, elevator or signs and then scan that floor’s marker.",
    "The third-, fourth- and fifth-floor markers share one visual pattern, so the application uses the selected room to choose the floor layout. Users must check the physical floor before scanning.",
    "Placement depends on a marker installed at the authored position, orientation and size. Alignment of walls and the route line can vary farther from the marker.",
    "Hazard warnings cover only authored, confirmed hazards. The application does not detect obstacles live or provide emergency routing.",
    "The application does not use GPS or voice guidance and does not cover outdoor or multi-building navigation.",
    "Floor models, room names and markers are authored in Unity, so changes in the building require updating the models and releasing a new build.",
    "The application has no user accounts or server connection, so it does not save user profiles or share data across devices.",
    "The application is installed from the website as an APK rather than through an app store, so Android may ask the user to allow the installation.",
]
for n, c in enumerate(LIMS, 1):
    numbered(cur, n, c)

body(cur, "The main components and objectives of the system were attained, as the summary of the test results in Table 9 shows. The rows "
          "are limited to the functions captured during development and field testing (Figures 16 to 19).")
caption_tbl(cur, "Table 9. Testing Result (Actual User)")
make_table(cur, ["Test Conducted", "Test Result"], [
    ["User opens the application", "The main navigation screen is displayed (Figure 16)."],
    ["User opens the room dropdown", "The list of destination rooms is displayed (Figure 16)."],
    ["User selects a room", "The destination dialog shows the room and its floor with map preview and AR options (Figure 17)."],
    ["User opens the map preview", "The expanded floor map shows the selected room (Figure 17)."],
    ["User starts AR navigation", "The scan guide appears and asks the user to frame the floor marker (Figure 18)."],
    ["User scans the printed floor marker", "The application recognizes the marker and places the floor model (Figures 18 and 19)."],
    ["User follows the AR route", "A route line is displayed in the camera view (Figure 19)."],
    ["User walks the hallway toward the room", "The route line leads toward the selected room, shown for Room 221 (Figure 19)."],
], [3400, 5135])

heading(cur, "PROJECT EVALUATION")
body(cur, "The tool used to evaluate the system was an instrument adapted from the ISO/IEC 25010:2023 product quality model [35]. The "
          "actual-user form assesses functional suitability, performance efficiency, compatibility, interaction capability, reliability "
          "and security. The IT-expert form assesses these six characteristics and also maintainability, flexibility and safety. Both "
          "forms use a five-point scale, with five (5) as the highest and one (1) as the lowest, interpreted as Excellent, Very Good, Good, "
          "Fair and Poor (Table 7). Actual users also answered the adapted HARUS [34], which uses a seven-point scale from 1 (Strongly "
          "Disagree) to 7 (Strongly Agree).")
au_t, it_f, hs_t = S["au_types"], S["it_fields"], S["hs_types"]
body(cur, f"Respondents included {AUN} actual users and {ITN} IT experts. The actual users were {au_t['Student']} students, {au_t['Parent']} "
          f"parents and {au_t['Employee']} employee. The IT experts came from IT support ({it_f['IT Support']}), software development "
          f"({it_f['Software Development']}) and networking ({it_f['Networking']}). Of the {S['au_all']} actual-user submissions, the first "
          f"{AUN} were analyzed. {HSN} actual users completed the HARUS. Table 10 shows the profile of the respondents, and Tables 11 to "
          f"13 summarize the evaluation results.")
caption_tbl(cur, "Table 10. Profile of the Respondents")
prof = []
for grp, cnt, tot in (("Actual users", au_t, AUN), ("IT experts", it_f, ITN), ("HARUS respondents", hs_t, HSN)):
    for k, v in cnt.items():
        prof.append([grp, k, str(v), pct(v, tot)])
    prof.append([grp, "Total", str(tot), "100.0%"])
make_table(cur, ["Respondent Group", "Category", "Frequency", "Percentage"], prof, [2600, 2835, 1550, 1550],
           ["left", "left", "center", "center"], bold_rows=[i for i, r in enumerate(prof) if r[1] == "Total"])

# IT experts table
body(cur, f"Table 11 below shows the summary of the mean score of the evaluation report from IT experts. Table 12 shows the summary of the "
          f"mean score of the evaluation result from the actual users.")
caption_tbl(cur, "Table 11. Summary of the Mean Score of the Evaluation Report from IT Experts")
rows = [[k, f2(v["mean"]), band(v["mean"])] for k, v in it_.items()]
rows.append(["Overall mean", f2(S["it_overall"]), band(S["it_overall"])])
make_table(cur, ["Indicators", "Mean", "Descriptive Meaning"], rows, [4235, 1900, 2400], ["left", "center", "center"], bold_rows=[len(rows) - 1])
for k, v in it_.items():
    body(cur, f"{k} has a weighted mean of {f2(v['mean'])}, which is {band(v['mean'])}. The IT experts agreed that {IT_MEANING[k]}.")
it_note = (" Response and processing times in AR also depend on the phone’s tracking and rendering capability, as discussed in Chapter III."
           if it_lo == "Performance Efficiency" else "")
it_comment_note = (" The IT experts left no substantive technical comments." if not S["it_comments"]
                   else " The IT experts’ comments are listed in the evaluation records.")
body(cur, f"The aggregate weighted mean rating by the {ITN} IT experts was {f2(S['it_overall'])}, with the remark “{band(S['it_overall'])}”. "
          f"{it_hi} has the highest mean at {f2(it_[it_hi]['mean'])}. {it_lo} has the lowest mean at {f2(it_[it_lo]['mean'])}, which is "
          f"{band(it_[it_lo]['mean'])}.{it_note}{it_comment_note}")

caption_tbl(cur, "Table 12. Summary of the Mean Score of the Evaluation Report from Actual Users")
rows = [[k, f2(v["mean"]), band(v["mean"])] for k, v in au.items()]
rows.append(["Overall mean", f2(S["au_overall"]), band(S["au_overall"])])
make_table(cur, ["Indicators", "Mean", "Descriptive Meaning"], rows, [4235, 1900, 2400], ["left", "center", "center"], bold_rows=[len(rows) - 1])
for k, v in au.items():
    body(cur, f"{k} has a weighted mean of {f2(v['mean'])}, which is {band(v['mean'])}. The actual users agreed that {AU_MEANING[k]}.")
c1 = S["au_items"]["C1"]
au_note = (f" Within Compatibility, the item on working properly on the user’s device had the lowest mean ({f2(c1)}). This fits the "
           f"application’s dependence on ARCore-compatible Android phones." if au_lo == "Compatibility" else "")
au_comment_note = (f" One actual user commented “{S['au_comments'][0]}”." if len(S["au_comments"]) == 1
                   else (f" {len(S['au_comments'])} actual users left comments." if S["au_comments"] else " The actual users left no comments."))
body(cur, f"The summary of the overall weighted mean evaluation by the {AUN} actual users was {f2(S['au_overall'])}, with a remark of "
          f"“{band(S['au_overall'])}”. It means that the application is highly acceptable to the respondents. {au_hi} has the highest mean "
          f"at {f2(au[au_hi]['mean'])}, and {au_lo} has the lowest at {f2(au[au_lo]['mean'])}.{au_note}{au_comment_note}")

caption_tbl(cur, "Table 13. Comparison of Mean Scores for the Six Shared Characteristics")
shared = list(au.keys())
rows = [[k, f2(au[k]["mean"]), band(au[k]["mean"]), f2(it_[k]["mean"]), band(it_[k]["mean"])] for k in shared]
make_table(cur, ["Indicators", "Actual Users", "Descriptive Meaning", "IT Experts", "Descriptive Meaning"], rows,
           [2700, 1300, 1650, 1300, 1585], ["left", "center", "center", "center", "center"])
two_low_au = set(sorted(au, key=lambda k: au[k]["mean"])[:2])
two_low_it = set(sorted(shared, key=lambda k: it_[k]["mean"])[:2])
common_low = sorted(two_low_au & two_low_it)
all_excellent = all(band(au[k]["mean"]) == "Excellent" and band(it_[k]["mean"]) == "Excellent" for k in shared)
cmp_text = ("Both groups rated every shared characteristic Excellent. " if all_excellent else
            "The two groups rated the shared characteristics as shown in Table 13. ")
if common_low:
    cmp_text += (f"{' and '.join(common_low)} {'was' if len(common_low) == 1 else 'were'} among the two lowest-rated characteristics in "
                 f"both groups. These characteristics depend most on the phone and its AR tracking.")
body(cur, cmp_text)

caption_tbl(cur, "Table 14. Adapted HARUS Results from Actual Users")
rows = [
    ["Manipulability", f2(hs["manip"][0]), f2(hs["manip"][1]), f2(hs["adj_manip"])],
    ["Comprehensibility", f2(hs["comp"][0]), f2(hs["comp"][1]), f2(hs["adj_comp"])],
    ["Overall", f2(hs["total"][0]), f2(hs["total"][1]), f2(hs["adj_total"])],
]
make_table(cur, ["Dimension", "Mean Score (0–100)", "Standard Deviation", "Mean Rating (1–7)"], rows, [2900, 2000, 1850, 1785],
           ["left", "center", "center", "center"], bold_rows=[2])
HS_NAMES = [
    "the physical effort of holding and positioning the phone", "comfort for the arms and hands",
    "how easy the phone was to hold during navigation", "ease of entering or selecting the destination room",
    "arm or hand fatigue", "ease of operating the controls", "keeping a firm grip on the phone", "simplicity of the steps",
    "the mental effort needed to understand the information", "the amount of information on screen",
    "readability of the information", "response speed of the display", "clarity of the information", "readability of words and symbols",
    "freedom from display flicker", "consistency of the information",
]
lo_a, lo_b = sorted(range(16), key=lambda i: S["hs_items_adj"][i])[:2]
physical = {0, 1, 2, 4, 6}
hs_why = (", which is expected when users hold a phone in front of them while scanning and walking" if {lo_a, lo_b} <= physical else "")
body(cur, f"Table 14 shows the adapted HARUS results from {HSN} actual users. The mean overall score was {f2(hs['total'][0])} out of 100. "
          f"Manipulability scored {f2(hs['manip'][0])} and Comprehensibility scored {f2(hs['comp'][0])}. After reversing the negatively "
          f"worded items so that a higher rating is always better, the mean ratings were {f2(hs['adj_manip'])} for Manipulability and "
          f"{f2(hs['adj_comp'])} for Comprehensibility on the 7-point scale. Both are well above the scale midpoint of 4.00, so users "
          f"perceived the application as comfortable to handle and clear to read. Comprehensibility was higher than Manipulability. The "
          f"lowest-rated items concerned {HS_NAMES[lo_a]} and {HS_NAMES[lo_b]}{hs_why}. Individual overall scores ranged from "
          f"{f2(min(hs['per_resp_total']))} to {f2(max(hs['per_resp_total']))}. "
          + ("The HARUS respondents left no comments." if not S["hs_comments"] else "Some HARUS respondents left comments."))
overall_remark = (f"“{band(S['au_overall'])}” from both the actual users ({f2(S['au_overall'])}) and the IT experts ({f2(S['it_overall'])})"
                  if band(S["au_overall"]) == band(S["it_overall"]) else
                  f"“{band(S['au_overall'])}” from the actual users ({f2(S['au_overall'])}) and “{band(S['it_overall'])}” from the IT experts ({f2(S['it_overall'])})")
body(cur, f"Overall, based on the results of the evaluation, the PLMUN AR Indoor Navigation application has an overall remark of "
          f"{overall_remark}. Its adapted HARUS score is {f2(hs['total'][0])} out of 100. The application is highly acceptable to the "
          f"respondents. {au_lo} (actual users) and {it_lo} (IT experts) received the lowest means, so these are the areas to examine first in future work.")

# ---- Chapter 5
chapter_title(cur, "CHAPTER V", "SUMMARY OF FINDINGS, CONCLUSIONS AND RECOMMENDATION")
heading(cur, "SUMMARY OF FINDINGS")
body(cur, "The study’s findings, which are based on the development, testing and evaluation of the application, are as follows:")
findings = []
for k in au:
    findings.append(f"{k}: Actual users rated it {f2(au[k]['mean'])} ({band(au[k]['mean'])}) and IT experts rated it {f2(it_[k]['mean'])} "
                    f"({band(it_[k]['mean'])}).")
for k in ("Maintainability", "Flexibility", "Safety"):
    findings.append(f"{k}: IT experts rated it {f2(it_[k]['mean'])} ({band(it_[k]['mean'])}).")
findings.append(f"Handheld AR usability: Actual users gave an adapted HARUS score of {f2(hs['total'][0])} out of 100, with "
                f"{f2(hs['manip'][0])} for Manipulability and {f2(hs['comp'][0])} for Comprehensibility.")
findings.append(f"Overall quality: The overall means were {f2(S['au_overall'])} from {AUN} actual users and {f2(S['it_overall'])} from "
                f"{ITN} IT experts, both Excellent.")
findings.append("Web documentation version: The documentation website was deployed at " + SITE + ". It is where users download the "
                "application and read the user manual. The respondents did not rate the website separately.")
for n, t in enumerate(findings, 1):
    numbered(cur, n, t)

heading(cur, "CONCLUSION")
body(cur, "Based on the problem raised in the study’s objectives and the findings of the evaluation, the following conclusions were drawn:")
concl = [
    "The Marker-Based Augmented Reality Mobile Application for Indoor Navigation and Route Guidance was developed for the second to "
    "fifth floors of the PLMUN main building using Unity, AR Foundation, the ARCore XR Plugin and Unity AI Navigation.",
    "The application recognizes registered marker images, places the floor model, and shows an AR route line to the selected room on "
    "the active floor.",
    "The application provides destination data and navigation support indoors through a room catalog with floor information and a "
    "labeled minimap, which can be used without camera access.",
    "The main functions of the application were demonstrated during testing, as summarized in Table 9.",
    f"The application received an overall rating of “Excellent” from actual users ({f2(S['au_overall'])}) and IT experts "
    f"({f2(S['it_overall'])}) using an instrument adapted from ISO/IEC 25010:2023, and an adapted HARUS score of {f2(hs['total'][0])} out of 100.",
    "The documentation website serves as the web version of the project. It is deployed online, and users download the application and "
    "read the user manual and documentation there.",
    "The application supports, but does not replace, building signs and staff guidance. Its known limits are the shared marker pattern "
    "on the third to fifth floors, route alignment that can vary farther from the marker, routes limited to one floor, and Android-only support.",
]
for n, t in enumerate(concl, 1):
    numbered(cur, n, t)

heading(cur, "RECOMMENDATION")
body(cur, "Based on the findings of the study, the researchers suggest the following:")
recs = [
    "Use distinct printed patterns for the third-, fourth- and fifth-floor markers and test them, so that each floor can be identified "
    "without relying on the selected room.",
    "Measure alignment error in metres at near and far checkpoints on each floor, and test more than one measured marker origin per floor "
    "to reduce drift farther from the marker.",
    "Test the application on more Android models and record device performance, such as response time and frame rate, to support the "
    "performance ratings.",
    "Add route guidance across floors, including stairs and elevators.",
    "Consider an iOS version using ARKit and accessibility features such as voice guidance.",
    "Update the floor models, room labels and minimaps whenever rooms, walls or markers change, and check the result in the search list, "
    "map and AR view.",
    "Publish a tested and signed release APK on the website with its version, release date, file size and checksum, and consider listing "
    "the application in an app store.",
    f"Repeat the evaluation after a semester of use with a larger group of IT experts and actual users, because this study analyzed "
    f"{AUN} actual users, {ITN} IT experts and {HSN} HARUS responses.",
    "Future researchers may study live obstacle detection and emergency evacuation routing, which were outside the scope of this study.",
]
for t in recs:
    bullet(cur, "●", t, 1)

cur.put(par_el("", page_break=True, line=240))

# ---------------------------------------------------------------- 5. References: fix, renumber by first appearance (IEEE)
def seg_par(template_p, segments):
    new = copy.deepcopy(template_p._p)
    for a in list(new.attrib):
        if a.endswith("paraId") or a.endswith("textId"):
            del new.attrib[a]
    rpr = new.find(qn("w:r")).find(qn("w:rPr"))
    for r in list(new.findall(qn("w:r"))):
        new.remove(r)
    for text, italic in segments:
        r = make_run(rpr, text)
        rp = r.find(qn("w:rPr"))
        for tag in ("w:i", "w:iCs"):
            for e in rp.findall(qn(tag)):
                rp.remove(e)
        if italic:
            rp.insert(1, parse_xml(f'<w:i xmlns:w="{W}" w:val="1"/>'))
            rp.insert(2, parse_xml(f'<w:iCs xmlns:w="{W}" w:val="1"/>'))
        new.append(r)
    return new


ref_pars = {}
for p in P[ref_idx + 1:]:
    m = re.match(r"^\[(\d+)\]", p.text.strip())
    if m:
        ref_pars[int(m.group(1))] = p
tpl = ref_pars[1]


FIXED = {
    4: [("[N] S. Jana and M. Chattopadhyay, “An event-driven university campus navigation system on Android platform,” in ", False),
        ("Proc. 2015 Applications and Innovations in Mobile Computing (AIMoC)", True), (", 2015, pp. 182–187, doi: 10.1109/AIMOC.2015.7083850.", False)],
    9: [("[N] E. Alqahtani, “A systematic literature review of the benefits of using augmented reality in higher education,” in ", False),
        ("ICERI2020 Proc.", True), (", 2020, pp. 327–330, doi: 10.21125/iceri.2020.0108.", False)],
    18: [("[N] M. B. Nendya, A. W. Mahastama, and B. Setiadi, “Augmented reality indoor navigation using NavMesh,” in ", False),
         ("Proc. 2023 1st IEEE Int. Conf. Smart Technology (ICE-SMARTec)", True), (", 2023, pp. 134–139, doi: 10.1109/ICE-SMARTECH59237.2023.10461972.", False)],
    20: [("[N] Y. Alkady, R. Rizk, D. M. Alsekait, A. S. Alluhaidan, and D. S. Abdelminaam, “SINS_AR: An efficient smart indoor navigation system based on augmented reality,” ", False),
         ("IEEE Access", True), (", vol. 12, pp. 109171–109183, 2024, doi: 10.1109/ACCESS.2024.3439357.", False)],
    21: [("[N] P. Hořejší, T. Macháč, and M. Šimon, “Reliability and accuracy of indoor warehouse navigation using augmented reality,” ", False),
         ("IEEE Access", True), (", vol. 12, pp. 94506–94519, 2024, doi: 10.1109/ACCESS.2024.3420732.", False)],
    22: [("[N] P. Verma, K. Agrawal, and V. Sarasvathi, “Indoor navigation using augmented reality,” in ", False),
         ("Proc. 2020 4th Int. Conf. Virtual and Augmented Reality Simulations (ICVARS)", True), (", 2020, pp. 58–63, doi: 10.1145/3385378.3385387.", False)],
    23: [("[N] K. Ruan and H. Jeong, “An augmented reality system using QR code as marker in Android smartphone,” in ", False),
         ("Proc. 2012 Spring Congr. Eng. Technol. (S-CET)", True), (", 2012, pp. 1–3, doi: 10.1109/SCET.2012.6342109.", False)],
    24: [("[N] T. O. Lee and T. M. Neeson, “Comparing handheld monoscopic and head-mounted stereoscopic optical see-through augmented reality indoor navigational aids across age and gender identity,” ", False),
         ("Virtual Reality", True), (", vol. 29, no. 3, Art. no. 102, 2025, doi: 10.1007/s10055-025-01169-2.", False)],
    25: [("[N] A. Gladston and A. Duraisamy, “Augmented reality indoor navigation using handheld devices,” ", False),
         ("Int. J. Virtual Augmented Reality", True), (", vol. 3, no. 1, pp. 1–17, 2019, doi: 10.4018/IJVAR.2019010101.", False)],
    28: [("[N] W. Zhang, Y. Li, P. Li, and Z. Feng, “A BIM and AR-based indoor navigation system for pedestrians on smartphones,” ", False),
         ("KSCE J. Civil Eng.", True), (", vol. 29, no. 1, Art. no. 100005, 2025, doi: 10.1016/j.kscej.2024.100005.", False)],
    32: [("[N] S. Kasprzak, A. Komninos, and P. Barrie, “Feature-based indoor navigation using augmented reality,” in ", False),
         ("Proc. 2013 9th Int. Conf. Intelligent Environments", True), (", 2013, pp. 100–107, doi: 10.1109/IE.2013.51.", False)],
}
FIXED[27] = [("[N] Unity Technologies, “AR Foundation.” Accessed: " + ACCESSED + ". [Online]. Available: https://docs.unity3d.com/Packages/com.unity.xr.arfoundation@6.6/manual/index.html", False)]
FIXED[49] = [("[N] Vercel, “Deploying to Vercel.” Accessed: " + ACCESSED + ". [Online]. Available: https://vercel.com/docs/deployments/overview", False)]
DROPPED = {3}

ref_head_el = ref_head._p
body_elems = []
el = doc.element.body[0]
for child in doc.element.body.iterchildren():
    if child is ref_head_el:
        break
    body_elems.append(child)

TOKEN = re.compile(r"\[(\d+)\]")
order = []
for child in body_elems:
    for t in child.iter(qn("w:t")):
        for m in TOKEN.finditer(t.text or ""):
            n = int(m.group(1))
            if n not in order:
                order.append(n)
missing = [n for n in order if n not in ref_pars and n not in FIXED]
assert not missing, f"cited but undefined: {missing}"
mapping = {old: new for new, old in enumerate(order, 1)}
uncited = sorted(set(ref_pars) | set(FIXED) - DROPPED - set(order))
uncited = [n for n in uncited if n not in order]
print("first-appearance order:", order)
print("uncited / dropped refs:", uncited)

for child in body_elems:
    for t in child.iter(qn("w:t")):
        if t.text and TOKEN.search(t.text):
            new = TOKEN.sub(lambda m: f"[{mapping[int(m.group(1))]}]", t.text)
            new = re.sub(r"\]\s\[", "], [", new)
            t.text = new

for p in list(ref_pars.values()):
    p._p.getparent().remove(p._p)
anchor = ref_head_el
new_paras = {}
for old in order:
    if old in FIXED:
        segs = [(s.replace("[N]", f"[{mapping[old]}]", 1) if k == 0 else s, it) for k, (s, it) in enumerate(FIXED[old])]
        new_p = seg_par(tpl, segs)
    else:
        new_p = copy.deepcopy(ref_pars[old]._p)
        first = new_p.find(qn("w:r")).find(qn("w:t"))
        first.text = re.sub(r"^\[\d+\]", f"[{mapping[old]}]", first.text)
    anchor.addnext(new_p)
    new_paras[old] = new_p
    anchor = new_p

# URL liveness for web references; refresh the access date only where the page still loads
for old in order:
    txt = ptext(new_paras[old])
    m = re.search(r"Available:\s*(https?://\S+)", txt)
    if m:
        try:
            req = urllib.request.Request(m.group(1), headers={"User-Agent": "Mozilla/5.0"})
            status = urllib.request.urlopen(req, timeout=20).status
        except Exception as e:  # noqa: BLE001
            status = f"ERR {type(e).__name__}"
        print(f"  ref [{mapping[old]}] {status} {m.group(1)[:80]}")
        if status == 200:
            for t in new_paras[old].iter(qn("w:t")):
                if t.text and "Dec. 6, 2026" in t.text:
                    t.text = t.text.replace("Dec. 6, 2026", ACCESSED)

doc.save(str(DEST))
print("saved", DEST)

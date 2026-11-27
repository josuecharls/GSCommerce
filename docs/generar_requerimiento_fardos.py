# -*- coding: utf-8 -*-
"""Documento funcional + valuación: módulo Fardos GSCommerce."""
from datetime import date, timedelta
from pathlib import Path

from docx import Document
from docx.enum.text import WD_ALIGN_PARAGRAPH, WD_LINE_SPACING
from docx.enum.table import WD_TABLE_ALIGNMENT, WD_ALIGN_VERTICAL
from docx.oxml.ns import qn, nsdecls
from docx.oxml import parse_xml
from docx.shared import Cm, Pt, RGBColor

OUT = Path(__file__).resolve().parent / "Requerimiento_Funcional_Fardos_GSCommerce.docx"

NAVY = RGBColor(0x1A, 0x36, 0x5D)
ACCENT = RGBColor(0x2B, 0x6C, 0xB0)
GRAY = RGBColor(0x4A, 0x55, 0x68)
AMBER = RGBColor(0xB7, 0x79, 0x1F)
GREEN = RGBColor(0x27, 0x67, 0x49)

MESES = {
    1: "enero", 2: "febrero", 3: "marzo", 4: "abril", 5: "mayo", 6: "junio",
    7: "julio", 8: "agosto", 9: "septiembre", 10: "octubre", 11: "noviembre", 12: "diciembre",
}


def set_run(run, *, bold=False, size=11, color=None, italic=False):
    run.bold = bold
    run.italic = italic
    run.font.size = Pt(size)
    run.font.name = "Calibri"
    run._element.rPr.rFonts.set(qn("w:eastAsia"), "Calibri")
    if color is not None:
        run.font.color.rgb = color


def add_para(doc, text, *, bold=False, size=11, color=None, align=WD_ALIGN_PARAGRAPH.JUSTIFY,
             space_before=0, space_after=6, italic=False):
    p = doc.add_paragraph()
    p.alignment = align
    p.paragraph_format.space_before = Pt(space_before)
    p.paragraph_format.space_after = Pt(space_after)
    p.paragraph_format.line_spacing_rule = WD_LINE_SPACING.SINGLE
    run = p.add_run(text)
    set_run(run, bold=bold, size=size, color=color, italic=italic)
    return p


def add_heading_custom(doc, text, level=1):
    p = doc.add_paragraph()
    p.alignment = WD_ALIGN_PARAGRAPH.LEFT
    p.paragraph_format.space_before = Pt(14 if level == 1 else 10)
    p.paragraph_format.space_after = Pt(6)
    run = p.add_run(text)
    set_run(run, bold=True, size=14 if level == 1 else 12, color=NAVY)
    if level == 1:
        pPr = p._p.get_or_add_pPr()
        pBdr = parse_xml(
            f'<w:pBdr {nsdecls("w")}>'
            '<w:bottom w:val="single" w:sz="12" w:space="4" w:color="2B6CB0"/>'
            "</w:pBdr>"
        )
        pPr.append(pBdr)
    return p


def shade_cell(cell, hex_color):
    tc = cell._tc
    tcPr = tc.get_or_add_tcPr()
    tcPr.append(parse_xml(f'<w:shd {nsdecls("w")} w:fill="{hex_color}" w:val="clear"/>'))


def set_cell_text(cell, text, *, bold=False, size=10, color=None, center=False):
    cell.text = ""
    p = cell.paragraphs[0]
    p.alignment = WD_ALIGN_PARAGRAPH.CENTER if center else WD_ALIGN_PARAGRAPH.LEFT
    p.paragraph_format.space_before = Pt(2)
    p.paragraph_format.space_after = Pt(2)
    run = p.add_run(text)
    set_run(run, bold=bold, size=size, color=color)
    cell.vertical_alignment = WD_ALIGN_VERTICAL.CENTER


def add_table(doc, headers, rows, col_widths=None):
    table = doc.add_table(rows=1 + len(rows), cols=len(headers))
    table.style = "Table Grid"
    table.alignment = WD_TABLE_ALIGNMENT.CENTER
    for i, h in enumerate(headers):
        cell = table.rows[0].cells[i]
        set_cell_text(cell, h, bold=True, size=10, color=RGBColor(0xFF, 0xFF, 0xFF), center=True)
        shade_cell(cell, "1A365D")
    for r_idx, row in enumerate(rows):
        for c_idx, val in enumerate(row):
            cell = table.rows[r_idx + 1].cells[c_idx]
            set_cell_text(cell, val, size=9)
            if r_idx % 2 == 1:
                shade_cell(cell, "F7FAFC")
    if col_widths:
        for row in table.rows:
            for i, w in enumerate(col_widths):
                row.cells[i].width = Cm(w)
    doc.add_paragraph().paragraph_format.space_after = Pt(4)
    return table


def bullet(doc, text, *, bold_prefix=None, size=10):
    p = doc.add_paragraph(style="List Bullet")
    p.paragraph_format.space_after = Pt(3)
    p.paragraph_format.space_before = Pt(0)
    if bold_prefix:
        set_run(p.add_run(bold_prefix), bold=True, size=size, color=NAVY)
        set_run(p.add_run(text), size=size, color=GRAY)
    else:
        set_run(p.add_run(text), size=size, color=GRAY)
    return p


def numbered(doc, text, size=10):
    p = doc.add_paragraph(style="List Number")
    p.paragraph_format.space_after = Pt(3)
    p.paragraph_format.space_before = Pt(0)
    set_run(p.add_run(text), size=size, color=GRAY)
    return p


def main():
    hoy = date.today()
    fecha_txt = f"{hoy.day} de {MESES[hoy.month]} de {hoy.year}"
    entrega = hoy + timedelta(days=28)
    entrega_txt = f"{entrega.day} de {MESES[entrega.month]} de {entrega.year}"

    doc = Document()
    for section in doc.sections:
        section.top_margin = Cm(2.0)
        section.bottom_margin = Cm(2.0)
        section.left_margin = Cm(2.2)
        section.right_margin = Cm(2.2)

    # Portada
    add_para(doc, "Charles Cipiriano Arevalo", bold=True, size=18, color=NAVY,
             align=WD_ALIGN_PARAGRAPH.CENTER, space_after=2)
    add_para(doc, "Desarrollador .NET · GSCommerce", size=11, color=ACCENT,
             align=WD_ALIGN_PARAGRAPH.CENTER, space_after=12)
    add_para(doc, "DOCUMENTO FUNCIONAL Y VALUACIÓN", bold=True, size=15, color=NAVY,
             align=WD_ALIGN_PARAGRAPH.CENTER, space_after=4)
    add_para(
        doc,
        "Módulo de Fardos (optimizado para escáner de mano)\n"
        "Registro · Edición · Confirmación · Guía de Remisión · PDF",
        size=11, color=GRAY, align=WD_ALIGN_PARAGRAPH.CENTER, space_after=14,
    )

    meta = doc.add_table(rows=5, cols=2)
    meta.alignment = WD_TABLE_ALIGNMENT.CENTER
    for i, (k, v) in enumerate([
        ("Elaborado por", "Charles Cipiriano Arevalo"),
        ("Proyecto", "GSCommerce — Módulo de Fardos"),
        ("Fecha", fecha_txt),
        ("Referencia", "REQ-FARDOS-2026"),
        ("Validez de la valuación", "30 días calendario"),
    ]):
        set_cell_text(meta.rows[i].cells[0], k, bold=True, size=10, color=RGBColor(0xFF, 0xFF, 0xFF))
        shade_cell(meta.rows[i].cells[0], "1A365D")
        set_cell_text(meta.rows[i].cells[1], v, size=10)
        meta.rows[i].cells[0].width = Cm(5.0)
        meta.rows[i].cells[1].width = Cm(11.5)

    add_para(doc, "", space_after=8)

    # 1. Objetivo
    add_heading_custom(doc, "1. Objetivo")
    add_para(
        doc,
        "Definir el comportamiento funcional del módulo de Fardos en GSCommerce y su valuación. "
        "El módulo permite registrar fardos por almacén mediante escaneo o digitación de códigos, "
        "editarlos antes de confirmar, generar la Guía de Remisión con el detalle consolidado y "
        "descargar un PDF del día con los fardos del almacén seleccionado. "
        "La interfaz del módulo estará optimizada para uso en celular / escáner de mano.",
        size=10, color=GRAY,
    )

    # 2. Alcance
    add_heading_custom(doc, "2. Alcance")
    add_para(doc, "Incluye:", size=10, color=GRAY, space_after=2)
    bullet(doc, "Registro de fardos (escaneo/digitación, totales, nombre automático y fecha).")
    bullet(doc, "Edición de fardos solo antes de confirmar (cantidad editable; demás campos de tabla bloqueados).")
    bullet(doc, "Confirmación de fardos (bloqueo de edición).")
    bullet(doc, "Generación de Guía de Remisión en ventana nueva, con consolidación de artículos repetidos y datos de remitente precargados; destinatario y transporte a mano.")
    bullet(doc, "Generación de PDF: título con fecha y almacén reales; 2 fardos por página.")
    bullet(doc, "Interfaz web del módulo optimizada para celular / escáner de mano (pantallas táctiles, campo de escaneo destacado, botones grandes, tabla usable en pantalla chica).")
    bullet(doc, "Normalización de código escaneado: si viene con sufijo de variante (ej. 051213-4), se registra solo el artículo general (051213).")
    add_para(doc, "No incluye (fuera de este requerimiento):", size=10, color=GRAY, space_after=2)
    bullet(doc, "Consulta de stock por tallas multi-tienda.")
    bullet(doc, "Inventario físico con flujo de aprobación.")
    bullet(doc, "Recepción en tienda escaneando vs. guía.")
    bullet(doc, "App nativa (Google Play / App Store) ni rediseño móvil de todo GSCommerce: solo este módulo.")
    bullet(doc, "Importación masiva por Excel (no forma parte de este flujo).")

    # 3. Actores
    add_heading_custom(doc, "3. Actores y precondiciones")
    bullet(doc, "Usuario de almacén autenticado en GSCommerce (usuario individual).")
    bullet(doc, "Almacén seleccionado al ingresar al módulo.")
    bullet(doc, "Códigos de artículo válidos según el maestro e impresión de etiquetas de GSCommerce.")
    bullet(doc, "Dispositivo: celular lectora / escáner de mano con navegador y escáner en modo teclado, o digitación manual del código.")

    # 4. Flujo principal
    add_heading_custom(doc, "4. Flujo principal — Registro de fardos")
    add_para(
        doc,
        "Secuencia operativa acordada:",
        size=10, color=GRAY, space_after=4,
    )
    numbered(doc, "Ingresa al módulo de Fardos.")
    numbered(doc, "Selecciona el almacén.")
    numbered(doc, "Presiona Nuevo fardo. El sistema muestra un campo de código y una tabla vacía.")
    numbered(doc, "Escanea o digita el código. El artículo se agrega solo a la tabla.")
    numbered(doc, "¿Hay más artículos? Si Sí → vuelve a escanear/digitar. Si No → continúa.")
    numbered(doc, "Presiona Terminado. El sistema calcula la cantidad total del fardo.")
    numbered(doc, "Presiona Guardar fardo. El sistema asigna nombre automático + fecha.")
    numbered(doc, "¿Registrar otro fardo? Si Sí → vuelve a Nuevo fardo. Si No → pasa a confirmar fardos.")

    add_heading_custom(doc, "4.1 Reglas de la tabla al registrar", level=2)
    bullet(doc, "Al escanear/digitar un código válido, la fila se agrega automáticamente.")
    bullet(doc, "Campos de la tabla bloqueados (solo lectura), excepto Cantidad, que se puede digitar.")
    bullet(doc, "Si se escanea un código ya presente en el fardo abierto (mismo artículo general), se incrementa la cantidad en esa fila; la cantidad permanece editable.")
    bullet(doc, "Código inexistente o inválido: no se agrega; se muestra mensaje claro.")
    bullet(doc, "Terminado recalcula el total de unidades del fardo.")
    bullet(doc, "Guardar fardo persiste el fardo con nombre automático (ej. correlativo del día/almacén) y fecha/hora de registro, asociado al almacén y al usuario.")

    add_heading_custom(doc, "4.2 Normalización del código escaneado (artículo general)", level=2)
    add_para(
        doc,
        "Cuando el escáner lea un código con sufijo de variante/talla, el sistema debe registrar solo el artículo en general, "
        "sin el sufijo.",
        size=10, color=GRAY,
    )
    add_table(
        doc,
        ["Código leído por el escáner", "Código que ingresa al fardo"],
        [
            ["051213-4", "051213"],
            ["000010-2", "000010"],
            ["000040", "000040 (sin cambio)"],
        ],
        col_widths=[8.0, 8.5],
    )
    bullet(doc, "Regla: si el código trae guion u otro separador de índice de variante (ej. 051213-4), se toma únicamente la parte izquierda (051213).")
    bullet(doc, "El fardo y la consolidación de la GRE operan a nivel de artículo general, no por talla/variante.")
    bullet(doc, "La descripción mostrada en tabla/PDF/GRE es la del artículo maestro correspondiente al código general.")

    add_heading_custom(doc, "4.3 Optimización para celular / escáner de mano", level=2)
    bullet(doc, "Pantallas del módulo pensadas para uso vertical en dispositivo de mano.")
    bullet(doc, "Campo de escaneo siempre visible y con foco listo para el siguiente código.")
    bullet(doc, "Botones principales (Nuevo fardo, Terminado, Guardar, Confirmar, Generar PDF/GRE) de tamaño táctil.")
    bullet(doc, "Tabla de detalle legible en pantalla chica; cantidad editable sin forzar zoom.")
    bullet(doc, "No requiere instalación desde tiendas de aplicaciones: se usa por navegador en el escáner de mano.")

    # 5. Edición
    add_heading_custom(doc, "5. Flujo de edición (antes de confirmar)")
    add_para(
        doc,
        "La edición es una rama transversal: puede ocurrir en cualquier momento mientras los fardos no estén confirmados. "
        "No depende de un único punto del flujo principal.",
        size=10, color=GRAY,
    )
    numbered(doc, "Editar un fardo — solo antes de confirmar.")
    numbered(doc, "Modifica los artículos. En la tabla, los campos permanecen bloqueados excepto Cantidad (editable por digitación). Se puede agregar o quitar líneas según las acciones permitidas de la pantalla de edición (escaneo/digitación de código para agregar; ajuste de cantidad).")
    numbered(doc, "Guarda los cambios — mismo fardo, mismo nombre.")
    add_para(
        doc,
        "Después de Confirmar fardos, la edición queda bloqueada. No se permiten cambios de detalle ni de cantidades.",
        size=10, color=AMBER, italic=True,
    )

    # 6. Confirmación y GRE
    add_heading_custom(doc, "6. Flujo — Confirmación y Guía de Remisión")
    numbered(doc, "Presiona Confirmar fardos. Los fardos dejan de ser editables.")
    numbered(doc, "Presiona Generar guía de remisión. Se abre en una ventana nueva (módulo GRE existente).")
    numbered(doc, "El sistema suma los artículos repetidos: un solo total por código de artículo general (consolidado de todos los fardos confirmados del conjunto).")
    numbered(doc, "El sistema llena los datos del remitente: almacén de los fardos y serie.")
    numbered(doc, "El usuario completa a mano: destinatario, transporte y demás datos de la GRE.")
    add_para(
        doc,
        "Aclaración: la automatización cubre el detalle de mercadería consolidado y el remitente (almacén/serie). "
        "Serie/numeración operativa, destinatario, conductor, vehículo y resto de campos SUNAT se completan manualmente en la ventana de la guía.",
        size=9, color=AMBER, italic=True,
    )

    # 7. PDF
    add_heading_custom(doc, "7. Flujo — Generar PDF de fardos")
    numbered(doc, "Presiona Generar PDF (botón del módulo de fardos).")
    numbered(doc, "El sistema reúne los fardos del día y del almacén elegido.")
    numbered(doc, "Arma las páginas: título + 2 fardos por página.")
    add_heading_custom(doc, "7.1 Título del PDF", level=2)
    add_para(
        doc,
        "El título debe decir exactamente, con valores reales:",
        size=10, color=GRAY, space_after=4,
    )
    add_para(
        doc,
        "FARDOS DÍA [fecha] ALMACÉN [nombre]",
        bold=True, size=11, color=NAVY, align=WD_ALIGN_PARAGRAPH.CENTER, space_after=6,
    )
    bullet(doc, "Ejemplo: FARDOS DÍA 18/11/2026 ALMACÉN PRINCIPAL")
    bullet(doc, "Fecha y nombre de almacén tomados del filtro/contexto del módulo al generar el PDF.")
    bullet(doc, "Cada página muestra hasta 2 fardos (nombre, detalle de códigos/cantidades y totales).")

    # 8. Estados
    add_heading_custom(doc, "8. Estados del fardo / conjunto")
    add_table(
        doc,
        ["Estado", "Qué se puede hacer"],
        [
            ["En registro / guardado", "Agregar fardos, editar cantidades (y líneas según pantalla), generar PDF del día/almacén."],
            ["Confirmado", "No editable. Permite Generar guía de remisión. PDF sigue disponible según filtro día/almacén."],
            ["GRE generada", "La guía se gestiona en el módulo SUNAT (completado manual de destinatario/transporte y emisión)."],
        ],
        col_widths=[4.5, 12.0],
    )

    # 9. Criterios de aceptación
    add_heading_custom(doc, "9. Criterios de aceptación")
    bullet(doc, "Se puede registrar un fardo escaneando/digitando códigos y ajustando solo la cantidad en la tabla.")
    bullet(doc, "Al escanear 051213-4 (u homólogo), en la tabla ingresa solo 051213.")
    bullet(doc, "Terminado calcula el total; Guardar asigna nombre automático + fecha.")
    bullet(doc, "Se pueden registrar varios fardos seguidos para el mismo almacén/día.")
    bullet(doc, "Editar funciona en cualquier momento antes de confirmar; tras confirmar, queda bloqueado.")
    bullet(doc, "Confirmar fardos bloquea edición de todos los fardos del conjunto confirmado.")
    bullet(doc, "Generar GRE abre ventana nueva, consolida por código de artículo general, precarga remitente (almacén/serie); el resto es manual.")
    bullet(doc, "Generar PDF usa el título «FARDOS DÍA [fecha] ALMACÉN [nombre]» y presenta 2 fardos por página.")
    bullet(doc, "El módulo es usable de forma cómoda en el escáner de mano (navegador).")
    bullet(doc, "Queda registrado el usuario y la fecha/hora de las operaciones relevantes (alta/edición/confirmación).")

    # 10. Valuación
    add_heading_custom(doc, "10. Valuación")
    add_para(
        doc,
        "La valuación contempla desarrollo sobre GSCommerce (pantallas del módulo, persistencia de fardos, "
        "reglas de edición/bloqueo, enlace a GRE existente, consolidación de ítems y PDF).",
        size=10, color=GRAY,
    )
    add_table(
        doc,
        ["Bloque", "Esfuerzo", "Monto (S/)"],
        [
            ["Módulo Fardos: registro, escaneo/digitación, totales, nombre automático", "Incluido", "—"],
            ["Normalización de código (sufijo variante → artículo general)", "Incluido", "—"],
            ["UI optimizada para celular / escáner de mano", "Incluido", "—"],
            ["Edición previa a confirmar (cantidad editable; bloqueo post-confirmación)", "Incluido", "—"],
            ["Confirmación + Generar GRE (ventana nueva, consolidación, remitente)", "Incluido", "—"],
            ["PDF del día/almacén (título dinámico, 2 fardos/página)", "Incluido", "—"],
            ["Pruebas en dispositivo de mano, ajustes finos y capacitación breve", "Incluido", "—"],
            ["TOTAL DESARROLLO", "3 a 4 semanas", "4,500.00"],
        ],
        col_widths=[9.5, 3.5, 3.5],
    )

    add_para(doc, "Condiciones comerciales:", size=10, color=GRAY, space_after=2)
    bullet(doc, "Inversión total: S/ 4,500.00 (cuatro mil quinientos y 00/100 soles).")
    bullet(doc, "Forma de pago: 50 % a la aceptación (S/ 2,250.00) y 50 % a la entrega operativa (S/ 2,250.00).")
    bullet(doc, f"Plazo: 3 a 4 semanas calendario desde el anticipo (referencial si se acepta hoy: hasta el {entrega_txt}).")
    bullet(doc, "El mantenimiento mensual vigente (S/ 350.00) se mantiene aparte y no se descuenta de este desarrollo.")
    bullet(doc, "Soporte post-entrega: 10 días calendario para correcciones del alcance aquí descrito.")

    add_heading_custom(doc, "10.1 Comparativo de esfuerzo", level=2)
    add_para(
        doc,
        "Este alcance incluye el flujo operativo de fardos, UI para escáner de mano, edición con reglas de bloqueo, "
        "confirmación, integración a GRE y PDF. "
        "Es menor que el proyecto logístico completo (stock por tallas, inventario con aprobación, recepción en tienda), que quedó fuera.",
        size=10, color=GRAY,
    )

    # 11. Fuera / dependencias
    add_heading_custom(doc, "11. Dependencias del cliente")
    bullet(doc, "Confirmar aceptación y anticipo para iniciar.")
    bullet(doc, "Disponibilidad para una prueba en almacén con el escáner de mano al cerrar la entrega (validar UI móvil y lectura de códigos).")
    bullet(doc, "Definir quién puede confirmar fardos y generar la GRE.")
    add_para(
        doc,
        "Los usuarios individuales, el maestro de artículos/códigos y la impresión de etiquetas ya existen en GSCommerce; no se solicitan al cliente como entregables de este documento.",
        size=9, color=GRAY, italic=True,
    )

    # 12. Aceptación
    add_heading_custom(doc, "12. Aceptación del requerimiento")
    add_para(
        doc,
        "Con la aceptación de este documento se da por válido el flujo funcional descrito y la valuación de S/ 4,500.00. "
        "Cambios de alcance posteriores se cotizan aparte.",
        size=10, color=GRAY,
    )

    add_para(doc, "", space_after=16)
    add_para(doc, "Atentamente,", size=10, color=GRAY, space_after=18)
    add_para(doc, "_______________________________", size=10, color=GRAY, space_after=2)
    add_para(doc, "Charles Cipiriano Arevalo", size=11, color=NAVY, bold=True, space_after=0)
    add_para(doc, "Desarrollador .NET — GSCommerce", size=9, color=GRAY, space_after=2)
    add_para(doc, fecha_txt, size=9, color=GRAY, space_after=12)

    doc.save(OUT)
    print(f"OK: {OUT}")


if __name__ == "__main__":
    main()

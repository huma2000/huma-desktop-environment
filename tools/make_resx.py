"""Generates Strings.resx (English, neutral) and Strings.es.resx (Spanish) for Jardines."""
import sys
from xml.sax.saxutils import escape

S = [
    # key, English, Spanish
    ("NewGarden", "New garden", "Nuevo jardín"),
    ("NewPortal", "New folder portal…", "Nuevo portal de carpeta…"),
    ("ChoosePortalFolder", "Choose a folder to show in a portal garden", "Elige una carpeta para mostrarla en un jardín portal"),
    ("FixAutoArrange", "⚠ Turn off desktop \"Auto arrange icons\" (needed for gardens)",
     "⚠ Desactivar «Organizar iconos automáticamente» del escritorio (necesario para los jardines)"),
    ("ShowGardens", "Show gardens and icons", "Mostrar jardines e iconos"),
    ("HideGardens", "Hide gardens and icons", "Ocultar jardines e iconos"),
    ("QuickHideMenu", "Quick-hide on the desktop", "Ocultación rápida en el escritorio"),
    ("TriggerCtrl", "Ctrl + double-click", "Ctrl + doble clic"),
    ("TriggerShift", "Shift + double-click", "Mayús + doble clic"),
    ("TriggerAlt", "Alt + double-click", "Alt + doble clic"),
    ("TriggerPlain", "Double-click (no key)", "Doble clic (sin tecla)"),
    ("TriggerOff", "Off", "Desactivada"),
    ("DrawToCreate", "Right-drag on the desktop draws a new garden",
     "Arrastrar con el botón derecho en el escritorio dibuja un jardín nuevo"),
    ("PushIconsAside", "Move icons out of a garden's way", "Apartar los iconos del camino de un jardín"),
    ("ApplyRules", "Apply sorting rules now", "Aplicar ahora las reglas de orden"),
    ("RulesApplied", "Sorted {0} item(s) into gardens.", "Se han ordenado {0} elemento(s) en jardines."),
    ("Snapshots", "Layout snapshots", "Instantáneas de la disposición"),
    ("SaveSnapshot", "Save current layout", "Guardar la disposición actual"),
    ("SnapshotSaved", "Layout snapshot saved.", "Instantánea de la disposición guardada."),
    ("RestoreSnapshot", "Restore {0}", "Restaurar {0}"),
    ("ConfirmRestore", "Replace the current gardens with this snapshot?", "¿Reemplazar los jardines actuales por esta instantánea?"),
    ("DisplayLayouts", "Display layouts", "Disposiciones por pantalla"),
    ("MonitorPrimary", "Primary: {0}×{1} at {2}%", "Principal: {0}×{1} al {2} %"),
    ("MonitorOther", "Monitor {3}: {0}×{1} at {2}%", "Monitor {3}: {0}×{1} al {2} %"),
    ("LayoutsRemembered", "{0} display setup(s) remembered", "{0} configuración(es) de pantalla recordada(s)"),
    ("ReapplyLayout", "Re-apply layout for this display setup", "Volver a aplicar la disposición de esta configuración de pantalla"),
    ("ForgetLayouts", "Forget layouts of other display setups…", "Olvidar las disposiciones de otras configuraciones de pantalla…"),
    ("ConfirmForgetLayouts", "Forget the garden positions saved for every display setup except the current one?",
     "¿Olvidar las posiciones de los jardines guardadas para todas las configuraciones de pantalla excepto la actual?"),
    ("Language", "Language", "Idioma"),
    ("LanguageAuto", "Automatic (same as Windows)", "Automático (igual que Windows)"),
    ("StartWithWindows", "Start with Windows", "Iniciar con Windows"),
    ("OpenSettingsFolder", "Open settings folder", "Abrir la carpeta de configuración"),
    ("Exit", "Exit", "Salir"),

    ("ArrangePrompt",
     "Jardines arranges your desktop icons inside gardens. For that, two desktop options must be off:\n\n"
     "    • Auto arrange icons\n    • Align icons to grid\n\n"
     "Turn them off now? (Desktop right-click → View. Your icons won't move until you put them in a garden.)",
     "Jardines coloca los iconos del escritorio dentro de los jardines. Para ello, dos opciones del escritorio deben estar desactivadas:\n\n"
     "    • Organizar iconos automáticamente\n    • Alinear iconos a la cuadrícula\n\n"
     "¿Desactivarlas ahora? (Clic derecho en el escritorio → Ver. Tus iconos no se moverán hasta que los pongas en un jardín.)"),

    ("ColorCharcoal", "Charcoal", "Carbón"),
    ("ColorSlateBlue", "Slate blue", "Azul pizarra"),
    ("ColorForest", "Forest", "Bosque"),
    ("ColorTeal", "Teal", "Verde azulado"),
    ("ColorPlum", "Plum", "Ciruela"),
    ("ColorWine", "Wine", "Vino"),
    ("ColorAmber", "Amber", "Ámbar"),
    ("ColorBlack", "Black", "Negro"),

    ("EmptyGarden", "Drag desktop icons here", "Arrastra aquí iconos del escritorio"),
    ("EmptyFolder", "This folder is empty", "Esta carpeta está vacía"),
    ("FolderNotFound", "Folder not found:\n{0}", "Carpeta no encontrada:\n{0}"),
    ("CouldNotOpen", "Couldn't open {0}\n\n{1}", "No se pudo abrir {0}\n\n{1}"),
    ("Open", "Open", "Abrir"),
    ("OpenFileLocation", "Open file location", "Abrir la ubicación del archivo"),
    ("RenameGardenMenu", "Rename garden…", "Cambiar el nombre del jardín…"),
    ("Color", "Color", "Color"),
    ("Opacity", "Background opacity", "Opacidad del fondo"),
    ("RollUp", "Roll up", "Plegar"),
    ("Unroll", "Unroll", "Desplegar"),
    ("OpenFolder", "Open folder", "Abrir carpeta"),
    ("OverflowMenu", "When icons don't fit", "Cuando los iconos no caben"),
    ("OverflowGrow", "Grow the garden", "Agrandar el jardín"),
    ("OverflowScroll", "Scroll", "Desplazar"),
    ("SortIcons", "Sort icons", "Ordenar iconos"),
    ("SortByName", "By name", "Por nombre"),
    ("SortByType", "By type", "Por tipo"),
    ("SortByDate", "By date modified (newest first)", "Por fecha de modificación (más recientes primero)"),
    ("AutoSortRulesMenu", "Auto-sort rules…", "Reglas de orden automático…"),
    ("DeleteGarden", "Delete garden", "Eliminar jardín"),
    ("RenameGardenTitle", "Rename garden", "Cambiar el nombre del jardín"),
    ("GardenTitleLabel", "Garden title:", "Nombre del jardín:"),
    ("AutoSortRulesTitle", "Auto-sort rules", "Reglas de orden automático"),
    ("AutoSortRulesPrompt",
     "New desktop items of these types will be moved into \"{0}\" automatically.\nSeparate with commas, e.g.  .pdf, .docx, {1}",
     "Los elementos nuevos del escritorio de estos tipos se moverán a «{0}» automáticamente.\nSepáralos con comas, p. ej.  .pdf, .docx, {1}"),
    ("FolderKeyword", "folder", "carpeta"),
    ("ConfirmSortExisting", "Sort matching icons that are already on the desktop now?",
     "¿Ordenar ahora los iconos que coinciden y ya están en el escritorio?"),
    ("DeleteDetailPortal", "The folder itself is not touched.", "La carpeta en sí no se modifica."),
    ("DeleteDetailGarden", "Its icons stay on the desktop where they are. Nothing is deleted.",
     "Sus iconos se quedan en el escritorio donde están. No se elimina nada."),
    ("ConfirmDelete", "Delete the garden \"{0}\"?\n{1}", "¿Eliminar el jardín «{0}»?\n{1}"),

    ("OK", "OK", "Aceptar"),
    ("Cancel", "Cancel", "Cancelar"),
]

HEADER = """<?xml version="1.0" encoding="utf-8"?>
<!-- Generated from one table so every language has the same keys. Edit the values freely. -->
<root>
  <resheader name="resmimetype"><value>text/microsoft-resx</value></resheader>
  <resheader name="version"><value>2.0</value></resheader>
  <resheader name="reader"><value>System.Resources.ResXResourceReader, System.Windows.Forms, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089</value></resheader>
  <resheader name="writer"><value>System.Resources.ResXResourceWriter, System.Windows.Forms, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089</value></resheader>
"""


def write(path, col):
    keys = [s[0] for s in S]
    assert len(keys) == len(set(keys)), "duplicate key"
    with open(path, "w", encoding="utf-8", newline="\r\n") as f:
        f.write(HEADER)
        for row in S:
            f.write(f'  <data name="{row[0]}" xml:space="preserve"><value>{escape(row[col])}</value></data>\n')
        f.write("</root>\n")


out = sys.argv[1]
write(out + "/Strings.resx", 1)
write(out + "/Strings.es.resx", 2)
print(len(S), "strings")

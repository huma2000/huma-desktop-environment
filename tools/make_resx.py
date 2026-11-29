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

    # appearance (garden menu)
    ("AppearanceMenu", "Appearance", "Apariencia"),
    ("ColorAuto", "Automatic (follows the theme)", "Automático (según el tema)"),
    ("ColorSnow", "Snow", "Nieve"),
    ("ColorSand", "Sand", "Arena"),
    ("ColorSky", "Sky", "Cielo"),
    ("BlurBackground", "Blurred background", "Fondo desenfocado"),
    ("TitleMenu", "Title", "Título"),
    ("TitleFont", "Font", "Fuente"),
    ("OtherFont", "Other font…", "Otra fuente…"),
    ("TitleFontTitle", "Title font", "Fuente del título"),
    ("TitleFontPrompt", "Name of an installed font (e.g. Arial):", "Nombre de una fuente instalada (p. ej. Arial):"),
    ("FontNotFound", "The font \"{0}\" isn't installed.", "La fuente «{0}» no está instalada."),
    ("TitleSize", "Size", "Tamaño"),
    ("TitleBold", "Bold", "Negrita"),
    ("TitleAlign", "Alignment", "Alineación"),
    ("AlignLeft", "Left", "Izquierda"),
    ("AlignCenter", "Center", "Centro"),
    ("AlignRight", "Right", "Derecha"),
    ("TitleIcon", "Icon", "Icono"),
    ("ChooseTitleIconMenu", "Choose icon…", "Elegir icono…"),
    ("ChooseTitleIcon", "Choose a picture or a file whose icon to show", "Elige una imagen o un archivo cuyo icono mostrar"),
    ("NoTitleIcon", "No icon", "Sin icono"),
    ("ImageFiles", "Pictures and icons", "Imágenes e iconos"),
    ("AnyFile", "Any file (uses its icon)", "Cualquier archivo (usa su icono)"),
    ("HideTitle", "Hide title (show on hover)", "Ocultar título (mostrar al pasar el ratón)"),
    ("ViewMenu", "View", "Vista"),
    ("ViewIcons", "Icons", "Iconos"),
    ("ViewList", "List", "Lista"),
    ("ViewDetails", "Details", "Detalles"),
    ("IconSizeMenu", "Icon size", "Tamaño de los iconos"),
    ("IconSmall", "Small", "Pequeños"),
    ("IconMedium", "Medium", "Medianos"),
    ("IconLarge", "Large", "Grandes"),
    ("IconExtraLarge", "Extra large", "Muy grandes"),
    ("LabelsMenu", "Labels", "Etiquetas"),
    ("ShowLabels", "Show names", "Mostrar nombres"),
    ("LabelLines", "Up to {0} line(s)", "Hasta {0} línea(s)"),
    ("ColumnName", "Name", "Nombre"),
    ("ColumnModified", "Date modified", "Fecha de modificación"),
    ("ColumnType", "Type", "Tipo"),
    ("ColumnSize", "Size", "Tamaño"),
    ("LockGarden", "Lock position and size", "Bloquear posición y tamaño"),

    # appearance (tray)
    ("SnappingMenu", "Snap gardens", "Ajustar jardines"),
    ("SnapToEdges", "To screen edges", "A los bordes de la pantalla"),
    ("SnapToGardens", "To other gardens", "A otros jardines"),
    ("SnapToGrid", "To a grid", "A una cuadrícula"),
    ("SnapHint", "Hold Alt to move freely", "Mantén Alt para moverlos libremente"),
    ("DesktopIconSize", "Desktop icon size", "Tamaño de los iconos del escritorio"),
    ("ThemeMenu", "Theme", "Tema"),
    ("ThemeAuto", "Same as Windows", "Igual que Windows"),
    ("ThemeLight", "Light", "Claro"),
    ("ThemeDark", "Dark", "Oscuro"),

    # drawn icons (standard gardens)
    ("IconStyleMenu", "Icon style", "Estilo de los iconos"),
    ("IconStyleDesktop", "Desktop icons (Explorer)", "Iconos del escritorio (Explorador)"),
    ("IconStyleDrawn", "Drawn by Jardines (own size, labels, views)", "Dibujados por Jardines (tamaño, etiquetas y vistas propios)"),
    ("IconStyleHint",
     "Desktop icons are your real icons, at Explorer's size. Drawn icons can have their own size, labels and list or details view; the real icons wait off screen and come back if you switch back or Jardines stops.",
     "Los iconos del escritorio son tus iconos reales, al tamaño del Explorador. Los dibujados pueden tener su propio tamaño, etiquetas y vista de lista o detalles; los reales esperan fuera de la pantalla y vuelven si cambias de estilo o Jardines se detiene."),
    ("RemoveFromGarden", "Remove from garden", "Quitar del jardín"),
    ("RenameItemTitle", "Rename", "Cambiar nombre"),
    ("RenameItemLabel", "New name:", "Nombre nuevo:"),
    ("CouldNotRename", "Couldn't rename {0}\n\n{1}", "No se pudo cambiar el nombre de {0}\n\n{1}"),

    # settings window
    ("SettingsMenu", "Settings…", "Configuración…"),
    ("SettingsTitle", "Jardines settings", "Configuración de Jardines"),
    ("SettingsGeneral", "General", "General"),
    ("SettingsGardens", "Gardens", "Jardines"),
    ("SettingsInterface", "Interface", "Interfaz"),
    ("SettingsDesktop", "Desktop", "Escritorio"),
    ("DesktopIconSizeHint", "Explorer's own setting: it applies to every desktop icon. For one garden only, use the \"Drawn by Jardines\" icon style.",
     "Es la opción del propio Explorador y se aplica a todos los iconos del escritorio. Para un solo jardín, usa el estilo de iconos «Dibujados por Jardines»."),
    ("GridSize", "Grid size", "Tamaño de la cuadrícula"),
    ("GardenHeading", "Garden", "Jardín"),
    ("PortalHeading", "Folder portal", "Portal de carpeta"),
    ("PortalListName", "{0} (portal)", "{0} (portal)"),
    ("PortalFolder", "Folder", "Carpeta"),
    ("RolledUpSetting", "Rolled up", "Plegado"),
    ("RulesHint", "File types that go straight into this garden, e.g. .pdf, .docx, {0}", "Tipos de archivo que van directamente a este jardín, p. ej. .pdf, .docx, {0}"),
    ("ItemsHeading", "Items", "Elementos"),
    ("LabelLinesSetting", "Lines per name", "Líneas por nombre"),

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

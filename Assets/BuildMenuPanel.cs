using RoadBuilder.Core.History;
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Меню строительства по макету Сони. Собирается кодом внутри мирового канваса.
/// Плитки вкладок «Тип» и «Объекты» создаются из BuildManager.catalog при первом открытии меню:
/// каждый BuildableItem = одна плитка, клик по ней вызывает BuildManager.SetBuildMode(индекс в каталоге).
/// Вкладка задаётся полем BuildableItem.category. Заполнить каталог: Construction > Sync Models To Menu.
/// Количество полос задаётся во вкладке «Сегмент».
/// Вариант под VR: вкладки, шрифт от 19, кнопки от 44 единиц канваса.
/// Иконки: BuildableItem.previewIcon, иначе спрайты Assets/Resources/UI/Icons/{ключ}.png (road, bridge, flyover, tunnel,
/// parking, lamp, bin, bench, bus, sign, fence, move, trash, anchor). Пока их нет, рисуется кружок с буквой.
/// </summary>
public class BuildMenuPanel : MonoBehaviour
{
    // Размеры в единицах канваса (масштаб канваса в сцене 0.002, то есть 600 ед. = 1.2 м)
    public const float W = 600f, H = 520f;
    const float HeaderH = 70f, TabsH = 52f, StatusH = 36f, Pad = 20f;
    const float ContentH = H - HeaderH - TabsH - StatusH;
    const float PaneW = W - Pad * 2f;

    // Палитра макета
    static readonly Color Cream = Hex("FFF8EC");
    static readonly Color Line = Hex("F3E6CF");
    static readonly Color TileCol = Hex("FFE8CC");
    static readonly Color TileSel = Hex("FFDCB0");
    static readonly Color SegCol = Hex("FFEFD8");
    static readonly Color ChipCol = Hex("FFF0DC");
    static readonly Color IconBg = Hex("FFF3E2");
    static readonly Color Orange = Hex("FF9F1C");
    static readonly Color Ink = Hex("3B2B1A");
    static readonly Color Mute = Hex("8A7558");
    static readonly Color Faint = Hex("B79C78");
    static readonly Color DisabledBg = Hex("EDE3D2");
    static readonly Color DisabledText = Hex("A89B88");
    static readonly Color Clear = new Color(1f, 1f, 1f, 0f);

    // плитка меню: либо объект из каталога, либо заглушка (stubLabel), либо инструмент
    class Entry
    {
        public string label;
        public string iconKey;
        public BuildableItem item;
        public string stubLabel;
    }

    class Choice
    {
        public string label;
        public Entry entry;
        public Image border, fill;
        public Text text;
        public Color fillNormal, fillSelected, textNormal, textSelected;
    }

    BuildManager buildManager;
    VRMenuController menu;
    Font font;
    RectTransform toolsActions, roadEditor;
    Text crumb, status;
    Image tabLine;
    readonly List<RectTransform> panes = new List<RectTransform>();
    readonly List<Text> tabLabels = new List<Text>();
    readonly List<RectTransform> tabRects = new List<RectTransform>();

    // выбор типа и придорожных объектов в одной группе, чтобы выбрано было что-то одно
    readonly List<Choice> pickGroup = new List<Choice>();

    [Header("Элементы интерфейса истории Undo/Redo")]
    public Button undoButton;
    public Image undoBgImage;
    public Image undoIconImage;
    public Text undoLabel;
    public Text undoBadge;
    public GameObject undoBadgeObj;

    public Button redoButton;
    public Image redoBgImage;
    public Image redoIconImage;
    public Text redoLabel;
    public Text redoBadge;
    public GameObject redoBadgeObj;

    public RoadBuilder.Core.History.IHistoryManager historyManager;
    IHistoryManager subscribedHistory;

    public void Init(BuildManager bm, VRMenuController mc)
    {
        buildManager = bm;
        menu = mc;
        font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (font == null) font = Resources.GetBuiltinResource<Font>("Arial.ttf");

        RectTransform rt = (RectTransform)transform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        Build(rt);
        if (isActiveAndEnabled)
            SubscribeToHistory();
    }

    void OnEnable()
    {
        if (undoButton != null && redoButton != null)
            SubscribeToHistory();
    }

    void OnDisable()
    {
        ClearRoadEditor();
        if (subscribedHistory == null) return;
        subscribedHistory.OnHistoryChanged -= UpdateHistoryButtons;
        subscribedHistory = null;
    }

    void SubscribeToHistory()
    {
        if (subscribedHistory != null) return;
        subscribedHistory = GetHistoryManager();
        subscribedHistory.OnHistoryChanged += UpdateHistoryButtons;
        UpdateHistoryButtons();
    }

    IHistoryManager GetHistoryManager()
    {
        return historyManager ??= UndoRedoManager.Instance;
    }

    void ApplyHistory(bool redo)
    {
        var history = UndoRedoManager.Instance;
        if (redo ? !history.CanRedo : !history.CanUndo)
        {
            status.text = redo ? "Нечего повторять" : "Нечего отменять";
            return;
        }

        string actionName = redo ? history.GetRedoActionName() : history.GetUndoActionName();
        bool success = redo ? history.Redo() : history.Undo();
        string result = success
            ? (redo ? "Повторено: " : "Отменено: ")
            : (redo ? "Не удалось повторить: " : "Не удалось отменить: ");
        status.text = result + actionName;
    }

    // ---------- сборка ----------

    void Build(RectTransform root)
    {
        AddImage(root, Cream, Rounded(), true);

        // шапка
        Label(root, 20, 10, 350, 34, "Строительство дорог", 26, Ink, TextAnchor.MiddleLeft, FontStyle.Bold);
        crumb = Label(root, 20, 42, 350, 24, "Проезжая часть > Дорога", 17, Mute, TextAnchor.MiddleLeft);
        undoButton = MakeHistoryButton(root, "UndoBtn", "undo", "↶", W - 168, 13, 44, 44,
            out undoBgImage, out undoIconImage, out undoLabel, out undoBadge, out undoBadgeObj, () => TriggerUndo());
        redoButton = MakeHistoryButton(root, "RedoBtn", "redo", "↷", W - 116, 13, 44, 44,
            out redoBgImage, out redoIconImage, out redoLabel, out redoBadge, out redoBadgeObj, () => TriggerRedo());
        Button closeButton = MakeFlat(root, "Close", W - 64, 13, 44, 44, "X", 20, Ink, TileCol, Circle(), () => menu.CloseMenu());
        SetupHeaderNavigation(undoButton, redoButton, closeButton);
        UpdateHistoryButtons();
        AddImage(NewPlaced("HeaderLine", root, 0, HeaderH - 1, W, 1), Line, null, false);

        // вкладки
        string[] tabs = { "Тип", "Сегмент", "Дорога", "Объекты", "Инструменты" };
        float tabW = W / tabs.Length;
        for (int i = 0; i < tabs.Length; i++)
        {
            int idx = i;
            RectTransform tr = NewPlaced("Tab_" + tabs[i], root, i * tabW, HeaderH, tabW, TabsH);
            AddImage(tr, Clear, null, true);
            Text t = Label(tr, 0, 0, tabW, TabsH, tabs[i], 19, Mute, TextAnchor.MiddleCenter);
            t.resizeTextForBestFit = true;
            t.resizeTextMinSize = 12;
            t.resizeTextMaxSize = 19;
            Button b = tr.gameObject.AddComponent<Button>();
            Flat(b);
            b.onClick.AddListener(() => SelectTab(idx));
            tabLabels.Add(t);
            tabRects.Add(tr);
        }
        AddImage(NewPlaced("TabsLine", root, 0, HeaderH + TabsH - 1, W, 1), Line, null, false);
        tabLine = AddImage(NewPlaced("TabUnderline", root, 0, HeaderH + TabsH - 4, tabW, 4), Orange, null, false);

        // содержимое
        RectTransform content = NewPlaced("Content", root, 0, HeaderH + TabsH, W, ContentH);
        panes.Add(BuildTypePane(content));
        panes.Add(BuildSegmentPane(content));
        panes.Add(BuildRoadPane(content));
        panes.Add(BuildSidePane(content));
        panes.Add(BuildToolsPane(content));

        // статус
        AddImage(NewPlaced("StatusLine", root, 0, H - StatusH, W, 1), Line, null, false);
        status = Label(root, Pad, H - StatusH, PaneW, StatusH, "Выберите тип объекта или откройте параметры сегмента.", 16, Mute, TextAnchor.MiddleLeft);
        status.resizeTextForBestFit = true;
        status.resizeTextMinSize = 12;
        status.resizeTextMaxSize = 16;

        SelectTab(0);
        // первый объект вкладки «Тип» (обычно «Дорога») выбран сразу, как в макете
        Choice first = pickGroup.Find(c => c.entry.item != null);
        if (first != null)
        {
            ApplyChoice(pickGroup, first);
            OnPick("Проезжая часть", first);
        }
    }

    // Вкладка «Тип»: все объекты каталога с категорией Roadway + заглушки, для которых ещё нет модели
    RectTransform BuildTypePane(RectTransform content)
    {
        RectTransform pane = NewPane(content, "Pane_Type");
        List<Entry> entries = CatalogEntries(BuildCategory.Roadway);
        foreach (string stub in new[] { "Эстакада", "Тоннель", "Парковка" })
        {
            if (entries.Exists(e => e.label.ToLowerInvariant() == stub.ToLowerInvariant())) continue;
            entries.Add(new Entry { label = stub, iconKey = IconKey(stub), stubLabel = stub });
        }
        MakeGrid(pane, entries, "Проезжая часть");
        return pane;
    }

    RectTransform BuildSegmentPane(RectTransform content)
    {
        RectTransform pane = NewPane(content, "Pane_Segment");
        float rowH = 52f, ctrlRight = PaneW;

        Row(pane, 0, rowH, "Количество полос", null);
        MakeSegment(pane, 0, ctrlRight, 232, new[] { "1", "2", "3" },
            (buildManager != null ? buildManager.RoadLanes : 1) - 1, false, "Количество полос", index =>
            {
                if (buildManager == null) return;
                buildManager.SetRoadLanes(index + 1);
                status.text = "Полос у новой дороги: " + buildManager.RoadLanes;
            });

        return pane;
    }

    RectTransform BuildRoadPane(RectTransform content)
    {
        RectTransform pane = NewPane(content, "Pane_Road");
        MakeCheck(pane, 0, "Тротуар", true);
        if (buildManager != null)
            MakeCheck(pane, 64, "Бордюр", buildManager.RoadCurbs, enabled =>
            {
                buildManager.SetRoadCurbs(enabled);
                status.text = enabled ? "Новая дорога с бордюром" : "Новая дорога без бордюра";
            });
        MakeCheck(pane, 128, "Столбы / фонари", false);
        return pane;
    }

    // Вкладка «Объекты»: все объекты каталога с категорией Roadside, по 6 на страницу
    RectTransform BuildSidePane(RectTransform content)
    {
        RectTransform pane = NewPane(content, "Pane_Side");
        MakeGrid(pane, CatalogEntries(BuildCategory.Roadside), "Придорожные объекты");
        return pane;
    }

    RectTransform BuildToolsPane(RectTransform content)
    {
        RectTransform toolsPane = NewPane(content, "Pane_Tools");
        RectTransform pane = NewPlaced("Actions", toolsPane, 0, 0, PaneW, ContentH);
        toolsActions = pane;
        float tw2 = (PaneW - 16f) / 2f;
        MakeActionTile(pane, 0, 0, tw2, 104, "undo", "Отмена (Undo)", () => TriggerUndo());
        MakeActionTile(pane, tw2 + 16f, 0, tw2, 104, "redo", "Повтор (Redo)", () => TriggerRedo());

        string[,] items = { { "move", "Переместить" }, { "trash", "Удалить" }, { "anchor", "Точка привязки" } };
        List<Choice> toolGroup = new List<Choice>();
        float tw = (PaneW - 32f) / 3f;
        for (int i = 0; i < 3; i++)
            MakeTile(pane, i * (tw + 16f), 116f, tw, 104,
                new Entry { label = items[i, 1], iconKey = items[i, 0] }, toolGroup, "Инструменты");

        MakeFlat(pane, "SelectRoad", 0, 232, PaneW, 52, "Редактировать дорогу", 22,
            Ink, TileCol, Rounded(), () =>
            {
                var construction = menu.GetComponent<VRConstructionController>();
                if (construction == null) return;
                menu.CloseMenu();
                construction.BeginRoadSelection();
                RoadBuilder.Core.UI.VRToastSystem.Instance.Show("Наведитесь на дорогу и нажмите курок", 4f);
            });
        return toolsPane;
    }

    public void EditRoad(RoadCarriageway road)
    {
        ClearRoadEditor();
        if (road == null || toolsActions == null) return;
        SelectTab(panes.IndexOf((RectTransform)toolsActions.parent));
        toolsActions.gameObject.SetActive(false);

        roadEditor = NewPlaced("RoadEditor", toolsActions.parent, 0, 0, PaneW, ContentH);
        int lanes = road.Lanes;
        bool curbs = road.Curbs;
        Label(roadEditor, 0, 0, PaneW, 52, "Редактировать дорогу", 24, Ink, TextAnchor.MiddleLeft);
        Row(roadEditor, 64, 52, "Количество полос", null);
        MakeSegment(roadEditor, 64, PaneW, 232, new[] { "1", "2", "3" }, lanes - 1,
            false, "Количество полос", index => lanes = index + 1);
        MakeCheck(roadEditor, 128, "Бордюр", curbs, enabled => curbs = enabled);

        float width = (PaneW - 16f) / 2f;
        MakeFlat(roadEditor, "ApplyRoad", 0, 200, width, 52, "Применить", 22,
            Ink, TileSel, Rounded(), () =>
            {
                bool changed = road != null && road.ApplySettings(lanes, curbs);
                ClearRoadEditor();
                status.text = changed ? "Настройки дороги применены" : "Нет изменений";
            });
        MakeFlat(roadEditor, "CancelRoad", width + 16f, 200, width, 52, "Отмена", 22,
            Ink, TileCol, Rounded(), ClearRoadEditor);
    }

    private void ClearRoadEditor()
    {
        if (roadEditor == null) return;
        roadEditor.gameObject.SetActive(false);
        Destroy(roadEditor.gameObject);
        roadEditor = null;
        toolsActions.gameObject.SetActive(true);
    }

    // ---------- элементы ----------

    void MakeTile(RectTransform parent, float x, float y, float w, float h, Entry entry,
                  List<Choice> group, string crumbGroup)
    {
        string label = entry.label;
        RectTransform rt = NewPlaced(label, parent, x, y, w, h);
        Image border = AddImage(rt, Clear, Rounded(), true);
        RectTransform fillRt = NewRect("Fill", rt);
        Stretch(fillRt, 3f);
        Image fill = AddImage(fillRt, TileCol, Rounded(), true);

        MakeIcon(rt, entry, w * 0.5f - 22f, 12f, 44f);
        Text t = Label(rt, 4, 62, w - 8, 34, label, 19, Mute, TextAnchor.MiddleCenter);
        t.resizeTextForBestFit = true;
        t.resizeTextMinSize = 12;
        t.resizeTextMaxSize = 19;

        Choice c = new Choice
        {
            label = label, entry = entry, border = border, fill = fill, text = t,
            fillNormal = TileCol, fillSelected = TileSel, textNormal = Mute, textSelected = Ink
        };
        group.Add(c);

        Button b = rt.gameObject.AddComponent<Button>();
        b.targetGraphic = fill;
        Tint(b);
        b.onClick.AddListener(() =>
        {
            // тип и придорожные объекты делят один выбор, инструменты отдельный
            List<Choice> g = group;
            if (crumbGroup != "Инструменты") g = pickGroup;
            ApplyChoice(g, c);
            OnPick(crumbGroup, c);
        });
    }

    void MakeIcon(RectTransform parent, Entry entry, float x, float y, float size)
    {
        string label = entry.label;
        RectTransform rt = NewPlaced("Icon", parent, x, y, size, size);
        Image img = rt.gameObject.AddComponent<Image>();
        img.raycastTarget = false;
        // приоритет: превью модели из BuildableItem, затем иконка из Resources, затем кружок с буквой
        Sprite custom = entry.item != null && entry.item.previewIcon != null ? entry.item.previewIcon : null;
        if (custom == null && !string.IsNullOrEmpty(entry.iconKey)) custom = Resources.Load<Sprite>("UI/Icons/" + entry.iconKey);
        if (custom != null)
        {
            img.sprite = custom;
            img.preserveAspect = true;
            img.color = Color.white;
            return;
        }
        img.sprite = Circle();
        img.color = IconBg;
        Text t = Label(rt, 0, 0, size, size, label.Substring(0, 1), 22, Orange, TextAnchor.MiddleCenter, FontStyle.Bold);
        t.raycastTarget = false;
    }

    void Row(RectTransform pane, float y, float h, string main, string sub)
    {
        if (sub == null)
        {
            Label(pane, 0, y, 280, h, main, 21, Ink, TextAnchor.MiddleLeft);
            return;
        }
        Label(pane, 0, y + 2, 280, 28, main, 21, Ink, TextAnchor.MiddleLeft);
        Label(pane, 0, y + 30, 280, 20, sub, 15, Faint, TextAnchor.MiddleLeft);
    }

    void MakeStepper(RectTransform pane, float y, float right, string name, int value)
    {
        float w = 200f;
        RectTransform rt = NewPlaced("Stepper_" + name, pane, right - w, y + 2, w, 48);
        AddImage(rt, ChipCol, Rounded(), true);
        Text val = Label(rt, 52, 0, 96, 48, value + " м", 21, Ink, TextAnchor.MiddleCenter, FontStyle.Bold);
        MakeFlat(rt, "Minus", 0, 0, 52, 48, "-", 28, Faint, Clear, null, () =>
        {
            value = Mathf.Max(1, value - 1);
            val.text = value + " м";
            Stub(name);
        });
        MakeFlat(rt, "Plus", 148, 0, 52, 48, "+", 28, Faint, Clear, null, () =>
        {
            value = Mathf.Min(999, value + 1);
            val.text = value + " м";
            Stub(name);
        });
    }

    void MakeChip(RectTransform pane, float y, float right, float w, string text, Color color, bool strong)
    {
        RectTransform rt = NewPlaced("Chip", pane, right - w, y + 6, w, 40);
        AddImage(rt, ChipCol, Rounded(), false);
        Label(rt, 0, 0, w, 40, text, 20, color, TextAnchor.MiddleCenter, strong ? FontStyle.Bold : FontStyle.Normal);
    }

    void MakeSegment(RectTransform pane, float y, float right, float w, string[] labels, int initial, bool filled, string name, System.Action<int> onSelected = null)
    {
        List<Choice> group = new List<Choice>();
        float gap = 8f;
        float bw = (w - gap * (labels.Length - 1)) / labels.Length;
        for (int i = 0; i < labels.Length; i++)
        {
            RectTransform rt = NewPlaced("Seg_" + labels[i], pane, right - w + i * (bw + gap), y + 1, bw, 50);
            Image border = AddImage(rt, Clear, Rounded(), true);
            RectTransform fillRt = NewRect("Fill", rt);
            Stretch(fillRt, 3f);
            Image fill = AddImage(fillRt, SegCol, Rounded(), true);
            Text t = Label(rt, 0, 0, bw, 50, labels[i], 20, Mute, TextAnchor.MiddleCenter);
            t.resizeTextForBestFit = true;
            t.resizeTextMinSize = 12;
            t.resizeTextMaxSize = 20;

            Choice c = new Choice
            {
                label = labels[i], border = border, fill = fill, text = t,
                fillNormal = SegCol, fillSelected = filled ? Orange : TileSel,
                textNormal = Mute, textSelected = filled ? Color.white : Ink
            };
            group.Add(c);

            Button b = rt.gameObject.AddComponent<Button>();
            b.targetGraphic = fill;
            Tint(b);
            int option = i;
            b.onClick.AddListener(() =>
            {
                ApplyChoice(group, c);
                if (onSelected != null) onSelected(option);
                else Stub(name);
            });
        }
        ApplyChoice(group, group[Mathf.Clamp(initial, 0, group.Count - 1)]);
    }

    void MakeCheck(RectTransform pane, float y, string label, bool on, Action<bool> onChanged = null)
    {
        RectTransform row = NewPlaced("Check_" + label, pane, 0, y, PaneW, 56);
        AddImage(row, Clear, null, true);
        RectTransform ring = NewPlaced("Ring", row, 0, 12, 32, 32);
        Image ringImg = AddImage(ring, Orange, Circle(), false);
        Image innerImg = AddImage(NewPlaced("Inner", ring, 3, 3, 26, 26), Cream, Circle(), false);
        Image dot = AddImage(NewPlaced("Dot", ring, 9, 9, 14, 14), Orange, Circle(), false);
        Label(row, 48, 0, PaneW - 48, 56, label, 22, Ink, TextAnchor.MiddleLeft);

        Action refresh = () =>
        {
            ringImg.color = on ? Orange : TileSel;
            innerImg.color = on ? TileCol : Cream;
            dot.enabled = on;
        };
        refresh();

        Button b = row.gameObject.AddComponent<Button>();
        Flat(b);
        b.onClick.AddListener(() =>
        {
            on = !on;
            refresh();
            if (onChanged != null) onChanged(on);
            else Stub(label);
        });
    }

    // ---------- поведение ----------

    void SelectTab(int index)
    {
        for (int i = 0; i < panes.Count; i++) panes[i].gameObject.SetActive(i == index);
        for (int i = 0; i < tabLabels.Count; i++)
        {
            bool on = i == index;
            tabLabels[i].color = on ? Ink : Mute;
            tabLabels[i].fontStyle = on ? FontStyle.Bold : FontStyle.Normal;
        }
        RectTransform tl = tabLine.rectTransform;
        RectTransform tab = tabRects[index];
        tl.anchoredPosition = new Vector2(tab.anchoredPosition.x, tl.anchoredPosition.y);
    }

    void ApplyChoice(List<Choice> group, Choice selected)
    {
        foreach (Choice c in group)
        {
            bool on = c == selected;
            c.border.color = on ? Orange : Clear;
            c.fill.color = on ? c.fillSelected : c.fillNormal;
            c.text.color = on ? c.textSelected : c.textNormal;
            c.text.fontStyle = on ? FontStyle.Bold : FontStyle.Normal;
        }
    }

    void OnPick(string group, Choice c)
    {
        crumb.text = group + " > " + c.label;
        if (group == "Инструменты")
        {
            Stub(c.label);
            return;
        }

        if (buildManager == null || buildManager.catalog == null)
        {
            Stub(c.label);
            return;
        }

        BuildableItem item = c.entry.item;
        bool isStub = false;
        if (item == null && c.entry.stubLabel != null)
        {
            // модели ещё нет: подставляем простую форму из кубов, в каталоге она остаётся до конца игры
            item = StubBuildItems.Create(c.entry.stubLabel);
            if (item != null)
            {
                buildManager.catalog.Add(item);
                c.entry.item = item;
                isStub = true;
            }
        }

        int index = item != null ? buildManager.catalog.IndexOf(item) : -1;
        if (index >= 0)
        {
            buildManager.SetBuildMode(index);
            status.text = (isStub ? "Заглушка в игре: " : "В игре выбрано: ") + item.itemName + ". Закройте панель и стройте.";
            VRConstructionController construction = menu.GetComponent<VRConstructionController>();
            if (construction != null) construction.PrepareForSelection();
        }
        else
        {
            Stub(c.label);
        }
    }

    // ---------- каталог -> плитки ----------

    // Плитки строятся из BuildManager.catalog: добавил BuildableItem в каталог, и он появился в меню
    List<Entry> CatalogEntries(BuildCategory category)
    {
        List<Entry> list = new List<Entry>();
        if (buildManager == null || buildManager.catalog == null) return list;
        foreach (BuildableItem it in buildManager.catalog)
        {
            if (it == null || it.ResolvedCategory != category) continue;
            string label = string.IsNullOrEmpty(it.itemName) ? it.name : it.itemName;
            list.Add(new Entry { label = label, iconKey = IconKey(label), item = it });
        }
        return list;
    }

    // ключ иконки в Resources/UI/Icons по имени объекта
    static string IconKey(string label)
    {
        string l = label.ToLowerInvariant();
        string[,] map =
        {
            { "эстакад", "flyover" }, { "мост", "bridge" }, { "тоннел", "tunnel" }, { "туннел", "tunnel" },
            { "парков", "parking" }, { "дорог", "road" }, { "фонар", "lamp" }, { "светофор", "lamp" },
            { "урн", "bin" }, { "мусор", "bin" }, { "лавоч", "bench" }, { "останов", "bus" },
            { "знак", "sign" }, { "огражд", "fence" }, { "шлагбаум", "fence" }
        };
        for (int i = 0; i < map.GetLength(0); i++)
            if (l.Contains(map[i, 0])) return map[i, 1];
        return null;
    }

    // Сетка 3 x 2 со страницами: в VR кнопки «<» и «>» надёжнее прокрутки
    void MakeGrid(RectTransform pane, List<Entry> entries, string crumbGroup)
    {
        const int perPage = 6;
        float tw = (PaneW - 32f) / 3f;
        int pages = Mathf.Max(1, Mathf.CeilToInt(entries.Count / (float)perPage));
        List<RectTransform> pageRects = new List<RectTransform>();

        for (int p = 0; p < pages; p++)
        {
            RectTransform page = NewPlaced("Page_" + p, pane, 0, 0, PaneW, 220);
            pageRects.Add(page);
            for (int k = 0; k < perPage; k++)
            {
                int i = p * perPage + k;
                if (i >= entries.Count) break;
                MakeTile(page, (k % 3) * (tw + 16f), (k / 3) * 116f, tw, 104, entries[i], pickGroup, crumbGroup);
            }
        }

        if (entries.Count == 0)
            Label(pane, 0, 0, PaneW, 104, "В каталоге нет объектов. Construction > Sync Models To Menu", 18, Faint, TextAnchor.MiddleCenter);

        if (pages <= 1) return;

        int current = 0;
        Text counter = Label(pane, 0, 240, PaneW, 48, "", 19, Mute, TextAnchor.MiddleCenter, FontStyle.Bold);
        Action show = () =>
        {
            for (int p = 0; p < pageRects.Count; p++) pageRects[p].gameObject.SetActive(p == current);
            counter.text = (current + 1) + " / " + pages;
        };
        MakeFlat(pane, "PrevPage", 0, 240, 120, 48, "<", 26, Ink, TileCol, Rounded(), () =>
        {
            current = (current + pages - 1) % pages;
            show();
        });
        MakeFlat(pane, "NextPage", PaneW - 120, 240, 120, 48, ">", 26, Ink, TileCol, Rounded(), () =>
        {
            current = (current + 1) % pages;
            show();
        });
        show();
    }

    void Stub(string what)
    {
        if (status != null) status.text = "Заглушка: «" + what + "» пока не влияет на постройку.";
    }

    // ---------- UI-хелперы ----------

    RectTransform NewPane(RectTransform content, string name)
    {
        RectTransform pane = NewPlaced(name, content, Pad, 14, PaneW, ContentH - 14);
        return pane;
    }

    static RectTransform NewRect(string name, Transform parent)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.layer = parent.gameObject.layer;
        RectTransform rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        return rt;
    }

    static RectTransform NewPlaced(string name, Transform parent, float x, float y, float w, float h)
    {
        RectTransform rt = NewRect(name, parent);
        Place(rt, x, y, w, h);
        return rt;
    }

    // положение от левого верхнего угла родителя, y вниз
    static void Place(RectTransform rt, float x, float y, float w, float h)
    {
        rt.anchorMin = new Vector2(0f, 1f);
        rt.anchorMax = new Vector2(0f, 1f);
        rt.pivot = new Vector2(0f, 1f);
        rt.anchoredPosition = new Vector2(x, -y);
        rt.sizeDelta = new Vector2(w, h);
    }

    static void Stretch(RectTransform rt, float inset)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = new Vector2(inset, inset);
        rt.offsetMax = new Vector2(-inset, -inset);
    }

    static Image AddImage(RectTransform rt, Color color, Sprite sprite, bool raycast)
    {
        Image img = rt.gameObject.AddComponent<Image>();
        img.sprite = sprite;
        img.type = (sprite != null && sprite.border != Vector4.zero) ? Image.Type.Sliced : Image.Type.Simple;
        img.color = color;
        img.raycastTarget = raycast;
        return img;
    }

    Text Label(Transform parent, float x, float y, float w, float h, string text, int size, Color color,
               TextAnchor anchor, FontStyle style = FontStyle.Normal)
    {
        RectTransform rt = NewPlaced("Text", parent, x, y, w, h);
        Text t = rt.gameObject.AddComponent<Text>();
        t.font = font;
        t.text = text;
        t.fontSize = size;
        t.color = color;
        t.alignment = anchor;
        t.fontStyle = style;
        t.supportRichText = false;
        t.horizontalOverflow = HorizontalWrapMode.Wrap;
        t.verticalOverflow = VerticalWrapMode.Truncate;
        t.raycastTarget = false;
        return t;
    }

    // плоская кнопка с текстом
    Button MakeFlat(RectTransform parent, string name, float x, float y, float w, float h, string text, int size,
                   Color textColor, Color bg, Sprite sprite, Action onClick)
    {
        RectTransform rt = NewPlaced(name, parent, x, y, w, h);
        AddImage(rt, bg, sprite, true);
        Label(rt, 0, 0, w, h, text, size, textColor, TextAnchor.MiddleCenter, FontStyle.Bold);
        Button b = rt.gameObject.AddComponent<Button>();
        Flat(b);
        b.onClick.AddListener(() => onClick());
        return b;
    }

    Button MakeHistoryButton(RectTransform parent, string name, string iconKey, string fallbackText,
                             float x, float y, float w, float h,
                             out Image bgImage, out Image iconImage, out Text labelText,
                             out Text badgeText, out GameObject badgeObj, Action onClick)
    {
        RectTransform rt = NewPlaced(name, parent, x, y, w, h);
        bgImage = AddImage(rt, TileCol, Rounded(), true);

        // Попытка загрузить кастомную иконку из Resources/UI/Icons/
        Sprite icon = Resources.Load<Sprite>("UI/Icons/" + iconKey);
        if (icon != null)
        {
            RectTransform iconRt = NewPlaced("Icon", rt, (w - 24f) / 2f, (h - 24f) / 2f, 24f, 24f);
            iconImage = iconRt.gameObject.AddComponent<Image>();
            iconImage.sprite = icon;
            iconImage.color = Ink;
            iconImage.raycastTarget = false;
            labelText = null;
        }
        else
        {
            iconImage = null;
            labelText = Label(rt, 0, 0, w, h, fallbackText, 22, Ink, TextAnchor.MiddleCenter, FontStyle.Bold);
        }

        // Индикатор-бейдж счетчика истории
        RectTransform badgeRt = NewPlaced("Badge", rt, w - 16f, -4f, 20f, 18f);
        AddImage(badgeRt, Orange, Circle(), false);
        badgeText = Label(badgeRt, 0, 0, 20f, 18f, "0", 11, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
        badgeObj = badgeRt.gameObject;
        badgeObj.SetActive(false);

        Button b = rt.gameObject.AddComponent<Button>();
        Flat(b);
        b.onClick.AddListener(() => onClick());
        RoadBuilder.Core.UI.VRTooltipTrigger.Attach(b.gameObject, name == "UndoBtn" ? "Отменить последнее действие [Ctrl+Z]" : "Повторить отменённое действие [Ctrl+Y]");
        return b;
    }

    void SetupHeaderNavigation(Button undo, Button redo, Button close)
    {
        if (undo == null || redo == null || close == null) return;
        Navigation navUndo = new Navigation { mode = Navigation.Mode.Explicit, selectOnRight = redo };
        Navigation navRedo = new Navigation { mode = Navigation.Mode.Explicit, selectOnLeft = undo, selectOnRight = close };
        Navigation navClose = new Navigation { mode = Navigation.Mode.Explicit, selectOnLeft = redo };
        undo.navigation = navUndo;
        redo.navigation = navRedo;
        close.navigation = navClose;
    }

    public void UpdateHistoryButtons()
    {
        var history = GetHistoryManager();
        bool canUndo = history.CanUndo;
        bool canRedo = history.CanRedo;
        int undoCount = history.UndoCount;
        int redoCount = history.RedoCount;

        if (undoButton != null)
        {
            undoButton.interactable = canUndo;
            if (undoBgImage != null) undoBgImage.color = canUndo ? TileCol : DisabledBg;
            if (undoLabel != null) undoLabel.color = canUndo ? Ink : DisabledText;
            if (undoIconImage != null) undoIconImage.color = canUndo ? Ink : DisabledText;
        }
        if (undoBadgeObj != null && undoBadge != null)
        {
            undoBadgeObj.SetActive(undoCount > 0);
            undoBadge.text = undoCount > 99 ? "99+" : undoCount.ToString();
        }

        if (redoButton != null)
        {
            redoButton.interactable = canRedo;
            if (redoBgImage != null) redoBgImage.color = canRedo ? TileCol : DisabledBg;
            if (redoLabel != null) redoLabel.color = canRedo ? Ink : DisabledText;
            if (redoIconImage != null) redoIconImage.color = canRedo ? Ink : DisabledText;
        }
        if (redoBadgeObj != null && redoBadge != null)
        {
            redoBadgeObj.SetActive(redoCount > 0);
            redoBadge.text = redoCount > 99 ? "99+" : redoCount.ToString();
        }
    }

    public void UpdateHistoryButtons(bool canUndo, bool canRedo)
    {
        UpdateHistoryButtons();
    }

    static void Flat(Button b)
    {
        Navigation nav = new Navigation();
        nav.mode = Navigation.Mode.None;
        b.navigation = nav;
        b.transition = Selectable.Transition.None;
    }

    static void Tint(Button b)
    {
        Navigation nav = new Navigation();
        nav.mode = Navigation.Mode.None;
        b.navigation = nav;
        b.transition = Selectable.Transition.ColorTint;
        ColorBlock cb = new ColorBlock();
        cb.normalColor = Color.white;
        cb.highlightedColor = new Color(0.94f, 0.94f, 1f, 1f);
        cb.pressedColor = new Color(0.82f, 0.82f, 0.9f, 1f);
        cb.selectedColor = Color.white;
        cb.disabledColor = new Color(0.78f, 0.78f, 0.78f, 0.5f);
        cb.colorMultiplier = 1f;
        cb.fadeDuration = 0.08f;
        b.colors = cb;
    }

    // ---------- процедурные спрайты ----------

    static Sprite roundedSprite, circleSprite;

    static Sprite Rounded()
    {
        if (roundedSprite == null) roundedSprite = MakeSprite(48, 16, true);
        return roundedSprite;
    }

    static Sprite Circle()
    {
        if (circleSprite == null) circleSprite = MakeSprite(64, 32, false);
        return circleSprite;
    }

    static Sprite MakeSprite(int size, int radius, bool sliced)
    {
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.wrapMode = TextureWrapMode.Clamp;
        tex.filterMode = FilterMode.Bilinear;
        tex.hideFlags = HideFlags.HideAndDontSave;
        Color32[] px = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float fx = x + 0.5f, fy = y + 0.5f;
                float cx = Mathf.Clamp(fx, radius, size - radius);
                float cy = Mathf.Clamp(fy, radius, size - radius);
                float d = Mathf.Sqrt((fx - cx) * (fx - cx) + (fy - cy) * (fy - cy));
                float a = Mathf.Clamp01(radius - d + 0.5f);
                px[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
            }
        }
        tex.SetPixels32(px);
        tex.Apply(false, true);
        Vector4 border = sliced ? new Vector4(radius, radius, radius, radius) : Vector4.zero;
        Sprite s = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, border);
        s.hideFlags = HideFlags.HideAndDontSave;
        return s;
    }

    static Color Hex(string hex)
    {
        Color c;
        ColorUtility.TryParseHtmlString("#" + hex, out c);
        return c;
    }

    void MakeActionTile(RectTransform parent, float x, float y, float w, float h, string key, string label, Action onClick)
    {
        RectTransform rt = NewPlaced(label, parent, x, y, w, h);
        AddImage(rt, Clear, Rounded(), true);
        RectTransform fillRt = NewRect("Fill", rt);
        Stretch(fillRt, 3f);
        Image fill = AddImage(fillRt, TileCol, Rounded(), true);

        MakeIcon(rt, new Entry { iconKey = key, label = label }, w * 0.5f - 22f, 12f, 44f);
        Text t = Label(rt, 4, 62, w - 8, 34, label, 18, Ink, TextAnchor.MiddleCenter);
        t.resizeTextForBestFit = true;
        t.resizeTextMinSize = 12;
        t.resizeTextMaxSize = 18;

        Button b = rt.gameObject.AddComponent<Button>();
        b.targetGraphic = fill;
        Tint(b);
        b.onClick.AddListener(() => onClick?.Invoke());
    }

    public void TriggerUndo()
    {
        var mgr = GetHistoryManager();
        if (mgr != null && mgr.CanUndo)
        {
            string actionName = mgr.GetUndoActionName();
            bool ok = mgr.Undo();
            if (ok)
            {
                if (status != null)
                {
                    status.text = "Отменено: " + (!string.IsNullOrEmpty(actionName) ? actionName : "действие");
                }
                RoadBuilder.Core.UI.VRToastSystem.Instance?.ShowUndoSuccess(actionName);
                RoadBuilder.Core.Feedback.VRFeedbackManager.Instance?.PlayUndoSuccess();
            }
        }
        else
        {
            if (status != null)
            {
                status.text = "Нечего отменять (история пуста)";
            }
            RoadBuilder.Core.UI.VRToastSystem.Instance?.ShowUndoEmpty();
            RoadBuilder.Core.Feedback.VRFeedbackManager.Instance?.PlayEmptyFailure();
        }
        UpdateHistoryButtons();
    }

    public void TriggerRedo()
    {
        var mgr = GetHistoryManager();
        if (mgr != null && mgr.CanRedo)
        {
            string actionName = mgr.GetRedoActionName();
            bool ok = mgr.Redo();
            if (ok)
            {
                if (status != null)
                {
                    status.text = "Повторено: " + (!string.IsNullOrEmpty(actionName) ? actionName : "действие");
                }
                RoadBuilder.Core.UI.VRToastSystem.Instance?.ShowRedoSuccess(actionName);
                RoadBuilder.Core.Feedback.VRFeedbackManager.Instance?.PlayRedoSuccess();
            }
        }
        else
        {
            if (status != null)
            {
                status.text = "Нечего повторять";
            }
            RoadBuilder.Core.UI.VRToastSystem.Instance?.ShowRedoEmpty();
            RoadBuilder.Core.Feedback.VRFeedbackManager.Instance?.PlayEmptyFailure();
        }
        UpdateHistoryButtons();
    }
}

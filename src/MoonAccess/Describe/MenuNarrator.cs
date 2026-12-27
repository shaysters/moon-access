using UnityEngine.InputSystem;
using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using MoonAccess.Speech;
using MoonAccess.World;
using ScenarioForge;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

namespace MoonAccess.Describe;

/// <summary>
/// Speaks the pause menu, its characters, notes and items lists, the save
/// and load screen and the name entry. The options menu has its own patch
/// (OptionsMenuPatch). K repeats the last thing spoken.
///
/// Which screen is open: UIStateController.curUIStateBehaviour.
/// Buttons and save files: Unity's EventSystem selection, read every tick
/// (PauseMenuUIState, SaveMenuUIState and VerticalSlotsGenericMenu all
/// select through UIStaticFunctions.SelectSelectable). A scrolling save list
/// keeps the same object and changes its file, so the file index counts too.
///
/// Notes and items do not: CentralPauseMenuManager.EnterSelectionState moves
/// the EventSystem back to the top button after the list has highlighted
/// its first line. Those lists are read where they change the highlight
/// (SimpleItemsMenu.NewSlotSelected, SimplePartyMemberSlot.Select).
/// </summary>
internal static class MenuNarrator
{
    private static MonoBehaviour? _screen;
    private static GameObject? _selected;
    private static int _file = -1;
    private static bool _inList;
    private static bool _confirming;
    private static SaveMenuUIState.SelectionState _saveStep;
    private static bool _keep;           // the next line must not cut off the one before it
    private static string _last = "";
    private static string _typed = "";

    private static AccessTools.FieldRef<MenuButtonElement, TextMeshProUGUI>? _label;
    private static AccessTools.FieldRef<PauseMenuUIState, CentralPauseMenuManager>? _central;
    private static AccessTools.FieldRef<PauseMenuUIState, CanvasGroupFader>? _quitFader;
    private static AccessTools.FieldRef<SimpleItemsMenu, List<SimpleItemSlot>>? _slots;
    private static AccessTools.FieldRef<SimpleItemsMenu, int>? _index;
    private static AccessTools.FieldRef<SimplePartyMemberSlot, TextMeshProUGUI>? _memberName, _memberBio;

    internal static void Attach(Harmony harmony)
    {
        try
        {
            _label = AccessTools.FieldRefAccess<MenuButtonElement, TextMeshProUGUI>("associatedText");
            _central = AccessTools.FieldRefAccess<PauseMenuUIState, CentralPauseMenuManager>("centralPanel");
            _quitFader = AccessTools.FieldRefAccess<PauseMenuUIState, CanvasGroupFader>("quitConfirmMenuFader");
            _slots = AccessTools.FieldRefAccess<SimpleItemsMenu, List<SimpleItemSlot>>("itemSlots");
            _index = AccessTools.FieldRefAccess<SimpleItemsMenu, int>("highlightedIndex");
            _memberName = AccessTools.FieldRefAccess<SimplePartyMemberSlot, TextMeshProUGUI>("nameLabel");
            _memberBio = AccessTools.FieldRefAccess<SimplePartyMemberSlot, TextMeshProUGUI>("descriptionLabel");
            harmony.Patch(AccessTools.Method(typeof(SimpleItemsMenu), "EnterSelectionState") ?? throw new MissingMethodException("EnterSelectionState"),
                prefix: new HarmonyMethod(typeof(MenuNarrator), nameof(ListOpening)), postfix: new HarmonyMethod(typeof(MenuNarrator), nameof(OnListOpened)));
            Patch(harmony, AccessTools.Method(typeof(SimpleItemsMenu), "NewSlotSelected"), nameof(OnListMoved));
            Patch(harmony, AccessTools.Method(typeof(SimplePartyMemberSlot), "Select"), nameof(OnMember));
            var save = AccessTools.Method(typeof(SaveMenuUIState), "SaveToSaveSlot") ?? throw new MissingMethodException("SaveToSaveSlot");
            harmony.Patch(save, prefix: new HarmonyMethod(typeof(MenuNarrator), nameof(BeforeSave)));
            Plugin.Log.LogInfo("[Menu] patched the notes, items and characters lists and saving.");
        }
        catch (Exception ex) { Plugin.Log.LogError($"[Menu] hooks missing, menus will not be fully spoken: {ex}"); }
    }

    private static void Patch(Harmony harmony, System.Reflection.MethodInfo? m, string postfix)
    {
        if (m == null) throw new MissingMethodException(postfix);
        harmony.Patch(m, postfix: new HarmonyMethod(typeof(MenuNarrator), postfix));
    }

    private static MonoBehaviour? Screen =>
        GameManagementBehaviour<UIStateController>.HasInstance() ? GameManagementBehaviour<UIStateController>.Instance.curUIStateBehaviour : null;

    /// <summary>A menu is open, so the map keys must stay quiet.</summary>
    internal static bool Showing => Screen != null;

    /// <summary>The player is typing a name: letters are text, not keys.</summary>
    internal static bool Typing => Screen is NameInputProcessingUIState;

    internal static void Repeat()
    {
        if (_last.Length > 0) SpeechRouter.Speak(_last);
    }

    private static void Say(string text, bool keepNext = false)
    {
        SpeechRouter.Speak(text, interrupt: !_keep);
        _keep = keepNext;
    }

    internal static void Tick()
    {
        var screen = Screen;
        if (screen != _screen)
        {
            if (screen == null) Patches.MainMenuReadyPatch.ScreenClosed();
            _screen = screen;
            _selected = null; _file = -1; _inList = false; _confirming = false;
            _saveStep = SaveMenuUIState.SelectionState.SaveLoadSelect;
            if (screen is PauseMenuUIState) Say(T("Pause menu."), keepNext: true);
            else if (screen is SaveMenuUIState s) Say(s.state == SaveMenuUIState.State.SaveFile ? T("Save the game.") : T("Load a game."), keepNext: true);
            else if (screen is NameInputProcessingUIState n)
            {
                _typed = n.nameInputField.text ?? "";
                _letter = -1;
                Say(_last = (Pad.InUse
                    ? F($"Type your answer, up to {n.maxCharacters} letters. Up and down choose a letter, right adds it, left deletes the last one, {Pad.Words("<Enter>")} finishes.")
                    : F($"Type your answer, up to {n.maxCharacters} letters, then press Enter.")) + (_typed.Length > 0 ? T(" Now: ") + _typed + "." : ""));
            }
        }
        if (screen == null || screen is OptionsMenuUIState) return;
        if (screen is NameInputProcessingUIState name) { PadTyping(name); Typed(name); return; }
        if (screen is PauseMenuUIState pause && PauseStep(pause)) return;
        if (screen is SaveMenuUIState save) SaveStep(save);
        Focus(screen);
    }

    /// <summary>True while a list of the pause menu is being read; its own hooks speak then.</summary>
    private static bool PauseStep(PauseMenuUIState pause)
    {
        var central = _central!(pause);
        bool inList = central != null && central.inSelectionState;
        if (inList != _inList) { _inList = inList; _selected = null; }
        var fader = _quitFader!(pause);
        bool confirming = fader != null && fader.isVisible;
        if (confirming != _confirming)
        {
            _confirming = confirming;
            // The question's first button is focused a frame later; the button
            // behind it still is now, and must not be read as an answer.
            var es = EventSystem.current;
            _selected = confirming && es != null ? es.currentSelectedGameObject : null;
            if (confirming) Say(Words(fader!.gameObject) is { Length: > 0 } q ? q : T("Quit?"), keepNext: true);
        }
        return inList && !confirming;
    }

    private static void SaveStep(SaveMenuUIState save)
    {
        if (save.selectionState == _saveStep) return;
        _saveStep = save.selectionState;
        _selected = null;
        switch (_saveStep)
        {
            case SaveMenuUIState.SelectionState.DeleteModal: Say(Words(save.deleteModalCanvasGroup.gameObject), keepNext: true); break;
            case SaveMenuUIState.SelectionState.OverwriteModal: Say(Words(save.overwriteModalCanvasGroup.gameObject), keepNext: true); break;
            case SaveMenuUIState.SelectionState.CopySelect: Say(DialogueNarrator.Clean(save.saveLoadPromptText.text), keepNext: true); break;
        }
    }

    private static void Focus(MonoBehaviour screen)
    {
        var es = EventSystem.current;
        var go = es != null ? es.currentSelectedGameObject : null;
        if (go == null) return;
        var file = go.GetComponent<SaveSlotUIElement>();
        // The save list selects its first file a frame before the screen itself changes.
        if (file != null && screen is not SaveMenuUIState) return;
        int index = file != null ? file.curValueIndex : -1;
        if (go == _selected && index == _file) return;
        bool other = go != _selected;
        _selected = go; _file = index; // first, so that something unreadable fails once, not on every frame
        string text = file != null ? FileText(file) : ButtonText(go);
        if (text.Length == 0)
        {
            if (TestMode.On && other) Plugin.Log.LogWarning($"[Menu] nothing to read on '{go.name}' in {screen.GetType().Name}.");
            return;
        }
        Say(_last = text);
    }

    private static string ButtonText(GameObject go)
    {
        var el = go.GetComponent<MenuButtonElement>();
        string text = el != null && _label!(el) != null ? DialogueNarrator.Clean(_label(el).text) : "";
        if (text.Length == 0)
        {
            var file = go.GetComponentInParent<SaveSlotUIElement>();
            if (file != null && file.copyButton != null && go == file.copyButton.gameObject) text = T("Copy");
            else if (file != null && file.deleteButton != null && go == file.deleteButton.gameObject) text = T("Delete");
        }
        if (text.Length == 0)
            text = string.Join(", ", go.GetComponentsInChildren<TMP_Text>().Select(t => DialogueNarrator.Clean(t.text)).Where(t => t.Length > 0));
        return text.Length > 0 ? F($"{text}, button") : "";
    }

    /// <summary>What the file shows: its name, the play time and the pictures of who is with you.</summary>
    private static string FileText(SaveSlotUIElement file)
    {
        var parts = new List<string> { DialogueNarrator.Clean(file.fileNumberText.text) };
        int i = file.curValueIndex;
        if (!GameManagementBehaviour<SavegameDataManager>.Instance.FileExists(i)) parts.Add(T("empty"));
        else
        {
            if (file.playTimeText != null) parts.Add(F($"play time {file.playTimeText.text}"));
            var data = RPGSavegameDataManager.Instance.rpgSavegameSlots[i].rpgSavegameData;
            foreach (int n in data.equippedPartyMemberIndexes)
                if (n >= 0 && Catalogue.Person(data.actorStateData[n].GetCharacterGraphicKey().key ?? "") is { Length: > 0 } who) parts.Add(T(who));
        }
        int count = GameManagementBehaviour<SavegameDataManager>.Instance.GetFileSlotsCount();
        return $"{string.Join(", ", parts)}. {Of(i + 1, count)}";
    }

    /// <summary>The words of a question box, without its buttons.</summary>
    private static string Words(GameObject box) => string.Join(" ", box.GetComponentsInChildren<TMP_Text>()
        .Where(t => t.enabled && t.GetComponentInParent<UnityEngine.UI.Selectable>() == null)
        .Select(t => DialogueNarrator.Clean(t.text)).Where(t => t.Length > 0));

    // Opening a list also highlights its first line; that is spoken once, with the list's title.
    private static bool _opening;
    public static void ListOpening() => _opening = true;

    public static void OnListOpened(SimpleItemsMenu __instance)
    {
        _opening = false;
        try
        {
            if (Screen is not PauseMenuUIState) return;
            string title = __instance.activeItemType == SimpleItemsMenu.itemType.notes ? T("Notes") : T("Items");
            var slots = _slots!(__instance);
            if (slots.Count == 0) { Say(_last = F($"{title}: empty.")); return; }
            Say(_last = $"{title}. {SlotText(__instance)}");
        }
        catch (Exception ex) { Plugin.Log.LogWarning($"[Menu] {ex}"); }
    }

    public static void OnListMoved(SimpleItemsMenu __instance)
    {
        try { if (!_opening && __instance.inSelectionState && Screen is PauseMenuUIState) Say(_last = SlotText(__instance)); }
        catch (Exception ex) { Plugin.Log.LogWarning($"[Menu] {ex}"); }
    }

    private static string SlotText(SimpleItemsMenu menu)
    {
        int i = _index!(menu);
        var held = menu.itemList[i];
        string text = DialogueNarrator.Clean(held.item.GetItemName());
        if (held.numberHeld > 1) text += $", {held.numberHeld}";
        string about = DialogueNarrator.Clean(held.item.GetFinalDescription() ?? "");
        return $"{text}. {(about.Length > 0 ? about + " " : "")}{Of(i + 1, menu.itemList.Count)}";
    }

    public static void OnMember(SimplePartyMemberSlot __instance)
    {
        try
        {
            if (Screen is not PauseMenuUIState pause || _central!(pause) is not { inSelectionState: true }) return;
            int i = __instance.transform.GetSiblingIndex(), count = GameManagementBehaviour<ActorManager>.Instance.curPartyMembers.Count;
            if (i >= count) return;
            Say(_last = $"{DialogueNarrator.Clean(_memberName!(__instance).text)}. {DialogueNarrator.Clean(_memberBio!(__instance).text)} {Of(i + 1, count)}");
        }
        catch (Exception ex) { Plugin.Log.LogWarning($"[Menu] {ex}"); }
    }

    private static int _savingFile = -1;
    private static bool _listening;

    /// <summary>
    /// The file is written a moment later (SaveActionController.SavingProcess),
    /// which then reports success or failure through DataSaved. Only that
    /// report is spoken. The conditions are the ones SaveToSaveSlot checks.
    /// </summary>
    public static void BeforeSave(SaveMenuUIState __instance, int slotIndex)
    {
        try
        {
            var files = GameManagementBehaviour<SavegameDataManager>.Instance;
            if (__instance.canvasGroupFader.IsFading()) return;
            if (files.savegameSlots[slotIndex].autoSaveSlot) { Say(T("The game saves here by itself. Choose another file.")); return; }
            if (!GameManagementBehaviour<UIStateController>.Instance.IsState(__instance)) return;
            if (!_listening) { files.DataSaved += OnSaved; _listening = true; }
            _savingFile = slotIndex;
        }
        catch (Exception ex) { Plugin.Log.LogWarning($"[Menu] {ex}"); }
    }

    private static void OnSaved(bool ok, int file)
    {
        if (file != _savingFile) return;
        _savingFile = -1;
        SpeechRouter.Speak(ok ? F($"Saved in file {file + 1}.") : T("The game could not save."), interrupt: false);
        _keep = true; // the menu closes by itself now, and "Pause menu" must wait
    }

    internal static string TypedNow => _typed;
    // The game takes its one typed answer in Latin or Cyrillic letters, and more (map 51: COBRA|кобра|코브라|kobra|コブラ).
    private static string Letters => Lang.Code switch
    {
        "ru" => "АБВГДЕЖЗИЙКЛМНОПРСТУФХЦЧШЩЪЫЬЭЮЯ",
        "uk" => "АБВГҐДЕЄЖЗИІЇЙКЛМНОПРСТУФХЦЧШЩЬЮЯ",
        _ => "ABCDEFGHIJKLMNOPQRSTUVWXYZ",
    };
    private static int _letter = -1;

    /// <summary>
    /// Letters from a controller. The game opens Steam's controller keyboard here
    /// (NameInputProcessingUIState.OpenSteamKeyboard), which is only drawn, and only in Big Picture.
    /// The answer goes in the way Enter would send it (OnSubmitted_NameInput).
    /// </summary>
    private static void PadTyping(NameInputProcessingUIState n)
    {
        if (Pad.Pressed() is not { } k) return;
        var field = n.nameInputField;
        string text = field.text ?? "";
        switch (k)
        {
            case Key.UpArrow:
            case Key.DownArrow:
                _letter = _letter < 0 ? 0 : (_letter + (k == Key.DownArrow ? 1 : Letters.Length - 1)) % Letters.Length;
                SpeechRouter.Speak(Letters[_letter].ToString());
                break;
            case Key.RightArrow:
                if (_letter < 0) { SpeechRouter.Speak(T("Choose a letter with up and down first.")); break; }
                if (text.Length >= n.maxCharacters) { SpeechRouter.Speak(F($"Full: {text}.")); break; }
                field.text = _typed = text + Letters[_letter];
                SpeechRouter.Speak(F($"{Letters[_letter]} added. {_typed}."));
                break;
            case Key.LeftArrow:
            case Key.Backspace:
                if (text.Length == 0) { SpeechRouter.Speak(T("Empty.")); break; }
                field.text = _typed = text.Substring(0, text.Length - 1);
                SpeechRouter.Speak(_typed.Length == 0 ? T("Empty.") : $"{_typed}.");
                break;
            case Key.Enter:
                SpeechRouter.Speak(text.Length == 0 ? T("Answer: nothing.") : F($"Answer: {text}."));
                n.OnSubmitted_NameInput(text);
                break;
        }
        _last = _typed.Length == 0 ? T("Empty.") : _typed;
    }

    private static void Typed(NameInputProcessingUIState n)
    {
        string now = n.nameInputField.text ?? "";
        if (now == _typed) return;
        if (now.Length > _typed.Length) SpeechRouter.Speak(now.Substring(_typed.Length));
        else SpeechRouter.Speak(now.Length == 0 ? T("Empty") : now);
        _typed = now;
        _last = now;
    }
}

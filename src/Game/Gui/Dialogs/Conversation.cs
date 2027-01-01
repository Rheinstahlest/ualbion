using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Config;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Transitions;
using UAlbion.Game.State;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui.Dialogs;

public class Conversation : GameComponent
{
    static readonly Vector2 ConversationPositionLeft = new(20, 20); // For 'give item' transitions
    static readonly Vector2 ConversationPositionRight = new(335, 20);

    PartyMemberId _partyMemberId;
    ConversationParticipantLabel _speakerLabel;
    readonly ICharacterSheet _npc;
    readonly Dictionary<WordId, WordStatus> _topics = [];

    ITextFormatter _tf;
    ConversationTextWindow _textWindow;
    ConversationTopicWindow _topicsWindow;
    ConversationOptionsWindow _optionsWindow;
    ConversationItemWindow _itemWindow;
    bool _done;

    // Dialogue state as kept by MAIN.EXE (0x3a4d7, 0x461cc): the last spoken text can bring its own answers
    // (blocks 10+) once, a menu text offers its answers every time, and a StandardOptions text can replace the standard questions (blocks 0-5).
    IText _pendingText;
    ushort _pendingSubId;
    bool _pendingExclusive;
    IText _menuText;
    ushort _menuSubId;
    bool _menuExclusive;
    IText _standardText;

    public Conversation(PartyMemberId partyMemberId, ICharacterSheet npc)
    {
        On<EndDialogueEvent>(_ => Close());
        On<UnloadMapEvent>(_ => Close());
        On<DataChangeEvent>(OnDataChange);
        On<ExecuteEvent>(OnExecute);

        _partyMemberId = partyMemberId;
        _npc = npc ?? throw new ArgumentNullException(nameof(npc));
    }

    void Close() => _done = true;

    /// <summary>Another member of the party goes on with the conversation (MAIN.EXE 0x35635)</summary>
    public void ChangeSpeaker(PartyMemberId id)
    {
        if (id == _partyMemberId || !_optionsWindow.IsActive)
            return;

        var game = Resolve<IGameState>();
        var sheet = game.GetSheet(id.ToSheet());
        if (id == Base.PartyMember.Mellthas)
        {
            Raise(new DescriptionTextEvent(_tf.Format(Base.SystemText.PartyPopup_MellthasCannotSpeak)));
            return;
        }

        if ((sheet.Languages & _npc.Languages) == 0)
        {
            Raise(new DescriptionTextEvent(_tf.Format(Base.SystemText.MapPopup_ThesePeopleDoNotSpeakTheSameLanguage)));
            return;
        }

        _partyMemberId = id;
        _speakerLabel.Remove();
        _speakerLabel = AttachChild(new ConversationParticipantLabel(sheet, false));
        Raise(new SetPartyLeaderEvent(id, 3, 0));
    }

    protected override void Subscribed()
    {
        Raise(new PushInputModeEvent(InputMode.Conversation));

        _tf = Resolve<ITextFormatter>();
        var game = TryResolve<IGameState>();
        var dialogs = Resolve<IDialogManager>();
        var sheet = game?.GetSheet(_partyMemberId.ToSheet()) ?? Assets.LoadSheet(_partyMemberId.ToSheet());

        // Seed this conversation's topic list with every keyword the party has already
        // discovered (from any NPC) so words carry across the whole roster, not just within
        // one chat. New words found here are shared back via DiscoverTopics → DiscoverWord.
        if (game != null)
            foreach (var word in game.DiscoveredWords)
                _topics.TryAdd(word, WordStatus.Mentioned);

        RemoveAllChildren(); // A shop was open in the meantime: the conversation goes on afterwards
        _speakerLabel = AttachChild(new ConversationParticipantLabel(sheet, false));
        AttachChild(new ConversationParticipantLabel(_npc, true));

        _textWindow = dialogs.AddDialog(depth => new ConversationTextWindow(depth));
        _optionsWindow = dialogs.AddDialog(depth => new ConversationOptionsWindow(depth) { IsActive = false });
        _topicsWindow = dialogs.AddDialog(depth => new ConversationTopicWindow(depth) { IsActive = false });
        _itemWindow = dialogs.AddDialog(depth => new ConversationItemWindow(depth) { IsActive = false });
    }

    (IText, BlockId?, BlockId)[] BuildStandardOptions()
    {
        if (_standardText != null)
            return BuildCustomStandardOptions(_standardText);

        var options = new List<(IText, BlockId?, BlockId)>
        {
            (_tf.Format(Base.SystemText.Dialog_WhatDoYouKnowAbout), null, BlockId.QueryWord),
            (_tf.Format(Base.SystemText.Dialog_WhatDoYouKnowAboutThisItem), null, BlockId.QueryItem),
        };

        // DLG-02: "What's your profession?" reads the NPC's event-text set; a word-set-only NPC
        // (EventSetId.IsNone) has none, so only offer it when an event set exists.
        if (!_npc.EventSetId.IsNone)
            options.Insert(0, (_tf.Format(Base.SystemText.Dialog_WhatsYourProfession), null, BlockId.Profession));

        // Recruitment / dismissal are offered only when the NPC's set actually has the chain
        // (ActionType 0x4 / 0x5). The chain bodies do the real add/remove_party_member.
        if (HasAction(ActionType.AskToJoin))
            options.Add((_tf.Format(Base.SystemText.Dialog_WouldYouLikeToJoinUs), null, BlockId.AskToJoin));
        if (HasAction(ActionType.AskToLeave))
            options.Add((_tf.Format(Base.SystemText.Dialog_IWouldLikeYouToLeaveUs), null, BlockId.AskToLeave));

        options.Add((_tf.Format(Base.SystemText.Dialog_ItsBeenNiceTalkingToYou), null, BlockId.Farewell));
        return options.ToArray();
    }

    // A character's own wording of the standard questions. Only the ones that the text contains are offered.
    (IText, BlockId?, BlockId)[] BuildCustomStandardOptions(IText text)
    {
        var options = new List<(IText, BlockId?, BlockId)>();
        void Add(int block, BlockId result)
        {
            if (HasBlock(text, block))
                options.Add((text, (BlockId)block, result));
        }

        if (!_npc.EventSetId.IsNone)
            Add(5, BlockId.Profession);
        Add(0, BlockId.QueryWord);
        Add(1, BlockId.QueryItem);

        if (HasAction(ActionType.AskToJoin))
            options.Add((_tf.Format(Base.SystemText.Dialog_WouldYouLikeToJoinUs), null, BlockId.AskToJoin));

        if (HasAction(ActionType.AskToLeave))
        {
            if (HasBlock(text, 3)) Add(3, BlockId.AskToLeave);
            else options.Add((_tf.Format(Base.SystemText.Dialog_IWouldLikeYouToLeaveUs), null, BlockId.AskToLeave));
        }

        if (HasBlock(text, 4)) Add(4, BlockId.Farewell);
        else options.Add((_tf.Format(Base.SystemText.Dialog_ItsBeenNiceTalkingToYou), null, BlockId.Farewell));

        return options.ToArray();
    }

    static bool HasBlock(IText text, int block) => text.GetBlocks().Any(x => (int)x.BlockId == block);

    static (IText, BlockId?, BlockId)[] BuildAnswers(IText text) =>
        text.GetBlocks()
            .Where(x => (int)x.BlockId >= 10)
            .Select(x => x.BlockId)
            .Distinct()
            .Select(x => (text, (BlockId?)x, x))
            .ToArray();

    void SetPending(IText text, ushort subId, bool exclusive)
    {
        _pendingText = text;
        _pendingSubId = subId;
        _pendingExclusive = exclusive;
    }

    static List<(IText, BlockId?, BlockId)> BuildExclusiveOptions(IText text)
    {
        var options = new List<(IText, BlockId?, BlockId)>();
        if (HasBlock(text, 0)) options.Add((text, (BlockId)0, BlockId.QueryWord));
        if (HasBlock(text, 1)) options.Add((text, (BlockId)1, BlockId.QueryItem));
        if (HasBlock(text, 3)) options.Add((text, (BlockId)3, BlockId.AskToLeave));
        if (HasBlock(text, 4)) options.Add((text, (BlockId)4, BlockId.Farewell));
        return options;
    }

    // True when the conversing NPC's event set (or word set) has a chain headed by this
    // action type with the default block/argument (AskToJoin/AskToLeave carry neither).
    bool HasAction(ActionType type)
    {
        if (!_npc.EventSetId.IsNone && Assets.LoadEventSet(_npc.EventSetId) is { } set
            && FindActionChain(set, type, 0, AssetId.None) != null)
            return true;
        if (!_npc.WordSetId.IsNone && Assets.LoadEventSet(_npc.WordSetId) is { } wordSet
            && FindActionChain(wordSet, type, 0, AssetId.None) != null)
            return true;
        return false;
    }

    public async AlbionTask Run()
    {
        await TriggerAction(ActionType.StartDialogue, 0, AssetId.None);

        while (!_done)
        {
            if (_optionsWindow.IsActive || !IsSubscribed)
                return;

            var (source, subId, exclusive) = _pendingText != null
                ? (_pendingText, _pendingSubId, _pendingExclusive)
                : (_menuText, _menuSubId, _menuExclusive);
            SetPending(null, 0, false);

            var answers = source == null ? null : BuildAnswers(source);
            var standardOptions = exclusive ? BuildExclusiveOptions(source).ToArray() : BuildStandardOptions();
            if (answers is not { Length: > 0 } && standardOptions.Length == 0) // Don't trap the player in an empty menu
                standardOptions = BuildStandardOptions();

            var blockId = await _optionsWindow.GetOption(answers, standardOptions);
            if (await BlockClicked(blockId, subId))
                break;
        }
    }

    async AlbionTask<bool> BlockClicked(BlockId blockId, ushort promptNumber = 0) // return true if conversation is complete
    {
        switch (blockId)
        {
            case BlockId.Profession:
                {
                    var setId = _npc.EventSetId.ToEventText();
                    var strings = (IStringSet)Resolve<IModApplier>().LoadAssetCached(setId);
                    if (strings == null) // DLG-02: defensive — no event-text set for this NPC
                        break;

                    ushort subId = 0;
                    for (ushort i = 0; i < strings.Count; i++)
                    {
                        var s = strings.GetString(new StringId(setId, i));
                        if (Tokeniser.Tokenise(s).Any(x => x.Token == Token.Block && x.Argument is 0))
                        {
                            subId = i;
                            break;
                        }
                    }

                    var text = _tf.Ink(Base.Ink.Yellow).Format(new StringId(setId, subId));
                    _textWindow.Show(text, BlockId.Profession);
                    await _textWindow.Closed();
                    break;
                }

            case BlockId.QueryWord:
                {
                    _topicsWindow.IsActive = true;
                    var wordId = await _topicsWindow.GetWord(_topics);

                    if (!wordId.IsNone)
                    {
                        var lookup = Resolve<IWordLookup>();
                        bool triggered = false;
                        foreach (var homonym in lookup.GetHomonyms(wordId))
                        {
                            if (await TriggerWordAction(homonym)) { triggered = true; break; }
                        }
                        // TXT-04: mark the CLICKED topic (its _topics key is wordId, the first
                        // homonym from WordLookup.Parse) as discussed — not the homonym that owned
                        // the chain, which may be a different id and leave the clicked row Mentioned.
                        if (triggered)
                            _topics[wordId] = WordStatus.Discussed;
                        else if (!await TriggerAnyArgument(ActionType.Unk2)) // Reply for words without an answer
                            await ShowSystemReply(IsPartyMember
                                ? Base.SystemText.Dialog_ICantTellYouAnythingAboutThisTom
                                : Base.SystemText.Dialog_ICannotSayAnythingAboutThis);
                    }
                    else if (_topicsWindow.WasUnknownWordEntered && !await TriggerAnyArgument(ActionType.Unk9)) // Reply for unknown words
                    {
                        await ShowSystemReply(IsPartyMember
                            ? Base.SystemText.Dialog_IDontUnderstandThatTom
                            : Base.SystemText.Dialog_IDontUnderstandThat);
                    }
                    break;
                }

            case BlockId.QueryItem:
                {
                    // "What do you know about this item?" — pick an item from the talking
                    // member's inventory, then fire the NPC's AskAboutItem action chain.
                    // Without a matching chain the NPC gives the standard brush-off.
                    var game = TryResolve<IGameState>();
                    var sheet = game?.GetSheet(_partyMemberId.ToSheet()) ?? Assets.LoadSheet(_partyMemberId.ToSheet());

                    var seen = new HashSet<ItemId>();
                    var items = new List<(ItemId, IText)>();
                    foreach (var slot in sheet.Inventory.EnumerateAll())
                    {
                        if (slot.Item.IsNone || slot.Item.Type != AssetType.Item || !seen.Add(slot.Item))
                            continue;
                        var item = Assets.LoadItem(slot.Item);
                        if (item == null)
                            continue;
                        items.Add((slot.Item, _tf.NoWrap().Format(item.Name)));
                    }

                    _itemWindow.IsActive = true;
                    var itemId = await _itemWindow.GetItem(items);
                    if (itemId.IsNone)
                        break;

                    // AskAboutItem chains key on (block = item class, 255 = any class) +
                    // the item id — try the item's own class first, then the wildcard.
                    var pickedItem = Assets.LoadItem(itemId);
                    byte itemClass = (byte)(pickedItem?.TypeId ?? 0);
                    _shownItem = itemId;
                    bool handled = await TriggerAction(ActionType.AskAboutItem, itemClass, itemId)
                                || await TriggerAction(ActionType.AskAboutItem, 255, itemId)
                                || await TriggerAction(ActionType.AskAboutItem, 0, itemId);

                    if (!handled)
                    {
                        var text = _tf.Ink(Base.Ink.Yellow).Format(Base.SystemText.Dialog_ImNotInterestedInThisItem);
                        _textWindow.Show(text, BlockId.MainText);
                        await _textWindow.Closed();
                    }
                    break;
                }

            case BlockId.AskToJoin:
                {
                    // The AskToJoin chain runs the prompt + add_party_member (and shows the
                    // "party complete" / recruit-response text itself). Only offered when the
                    // chain exists, so a false return here is unexpected — log via the default.
                    if (!await TriggerAction(ActionType.AskToJoin, 0, AssetId.None))
                        Warn("Conversation: AskToJoin offered but no chain ran");
                    break;
                }

            case BlockId.AskToLeave:
                {
                    // The AskToLeave chain runs the prompt + remove_party_member (which clears
                    // the member's home-NPC RemovedNpcs bit — see Party.OnRemovePartyMember).
                    if (!await TriggerAction(ActionType.AskToLeave, 0, AssetId.None))
                        Warn("Conversation: AskToLeave offered but no chain ran");
                    break;
                }

            case BlockId.Farewell:
                {
                    if (await TriggerAction(ActionType.FinishDialogue, 0, AssetId.None))
                        return true; // If there was a custom finish-dialogue script then we don't need to show the default message

                    var text = _tf.Ink(Base.Ink.Yellow).Format(Base.SystemText.Dialog_Farewell);
                    _textWindow.Show(text, BlockId.MainText);
                    await _textWindow.Closed();
                    return true;
                }

            default:
                {
                    // Numbered conversation options (regular block ids start at 10) dispatch a
                    // DialogueLine action keyed by (block, prompt-number). The prompt number is
                    // the SubId of the text event that presented the options — RE'd shape:
                    // `action DialogueLine <block> PromptNumber.<subId>` (AlbionDecompilerTests).
                    // These chains carry the branching dialogue, recruitment (add_party_member
                    // behind a prompt_player), quest beats, etc. — the bulk of conversation flow.
                    if ((int)blockId >= 10)
                    {
                        var promptArg = new AssetId(AssetType.PromptNumber, promptNumber);
                        if (!await TriggerAction(ActionType.DialogueLine, (byte)blockId, promptArg))
                            Warn($"Conversation: no DialogueLine chain for block {(int)blockId} prompt {promptNumber}");
                        break;
                    }

                    // MainText (-1) is a UiText filtering pseudo-id never dispatched here.
                    // Anything else is malformed data.
                    Warn($"Conversation: unhandled block id {blockId}");
                    break;
                }
        }

        return false;
    }

    protected override void Unsubscribed()
    {
        if (_textWindow == null) // Already closed, e.g. by loading a game during the conversation
            return;

        _textWindow.Remove();
        _topicsWindow.Remove();
        _optionsWindow.Remove();
        _itemWindow.Remove();

        _textWindow = null;
        _topicsWindow = null;
        _optionsWindow = null;
        _itemWindow = null;

        Raise(new PopInputModeEvent());
    }

    bool IsPartyMember => _npc.Id.Type == AssetType.PartySheet;

    async AlbionTask ShowSystemReply(TextId textId)
    {
        _textWindow.Show(_tf.Ink(Base.Ink.Yellow).Format(textId), BlockId.MainText);
        await _textWindow.Closed();
    }

    // The text belongs to the event chain that is running, which can come from the word set that several
    // people share (e.g. the crew of the Toronto) rather than from the person's own event set.
    StringSetId TextSource =>
        Context is EventContext { EventSet: { } set } && set.Id.Type == AssetType.EventSet
            ? set.StringSetId
            : _npc.EventSetId.ToEventText();

    void DiscoverTopics(IEnumerable<WordId> topics)
    {
        var state = TryResolve<IGameState>();
        foreach (var topic in topics)
        {
            if (!_topics.TryGetValue(topic, out var currentStatus) || currentStatus == WordStatus.Unknown)
                _topics[topic] = WordStatus.Mentioned;
            // Share the discovery across NPCs so the word stays askable elsewhere.
            state?.DiscoverWord(topic);
        }
    }

    public async AlbionTask OnText(TextEvent mapTextEvent)
    {
        ArgumentNullException.ThrowIfNull(mapTextEvent);

        switch (mapTextEvent.Location)
        {
            case TextLocation.Conversation:
            case TextLocation.NoPortrait:
                {
                    var text = _tf.Ink(Base.Ink.Yellow).Format(mapTextEvent.ToId(TextSource));
                    var topics = text.GetBlocks().SelectMany(x => x.Words);
                    DiscoverTopics(topics);
                    if (mapTextEvent.Location == TextLocation.Conversation)
                        SetPending(text, mapTextEvent.SubId, false);

                    // The answers are offered in the options window, not in the spoken text
                    _textWindow.Show(text, HasBlock(text, (int)BlockId.MainText) ? BlockId.MainText : null);
                    await _textWindow.Closed();
                    return;
                }

            // Sets the menu that comes back after every answer until another text replaces it. The text itself
            // isn't shown: it is normally the one that has just been spoken. Type 12 has no standard questions.
            case TextLocation.ConversationOptions:
            case (TextLocation)12:
                {
                    _menuText = mapTextEvent.SubId == 255
                        ? null
                        : _tf.Ink(Base.Ink.Yellow).Format(mapTextEvent.ToId(TextSource));
                    _menuSubId = mapTextEvent.SubId;
                    _menuExclusive = mapTextEvent.Location != TextLocation.ConversationOptions;

                    if (_menuText != null)
                        DiscoverTopics(_menuText.GetBlocks().SelectMany(x => x.Words));
                    return;
                }

            // Shows the text, then offers only the answers that it contains
            case TextLocation.ConversationQuery:
                {
                    var text = _tf.Ink(Base.Ink.Yellow).Format(mapTextEvent.ToId(TextSource));
                    DiscoverTopics(text.GetBlocks().SelectMany(x => x.Words));
                    SetPending(text, mapTextEvent.SubId, true);

                    // MainText only — keep the numbered response blocks out of the NPC text popup
                    _textWindow.Show(text, BlockId.MainText);
                    await _textWindow.Closed();
                    return;
                }

            case TextLocation.StandardOptions:
                {
                    // In the original game the StandardOptions text event doesn't block the chain:
                    // the chain continues (showing the greeting text etc.) and the standard options
                    // menu is presented afterwards (see Run()'s loop). Blocking here swallowed the
                    // player's first click and hid the greeting until after a click.
                    _standardText = mapTextEvent.SubId == 255
                        ? null
                        : _tf.Format(mapTextEvent.ToId(TextSource));
                    return;
                }
        }

        // Actions to check: StartDialogue, DialogueLine #,#, DialogueLine WORD, EndDialogue

        /*
            Enumerable.Empty<(IText, IEvent)>(), true
            ));

        if(addStandardOptions)
        {
        }
        */
    }

    void OnDataChange(IDataChangeEvent e) // Handle item transitions when the party receives items
    {
        if (e is not ChangeItemEvent { Operation: NumericOperation.AddAmount } cie)
            return;

        var transitionEvent = new LinearItemTransitionEvent(cie.ItemId,
            (int)ConversationPositionRight.X,
            (int)ConversationPositionRight.Y,
            (int)ConversationPositionLeft.X,
            (int)ConversationPositionLeft.Y,
            null);
        Raise(transitionEvent);
    }

    async AlbionTask<bool> TriggerWordAction(WordId wordId)
    {
        // TXT-04: the "Discussed" mark is applied by the caller against the CLICKED topic key, not
        // here against the (possibly different) homonym that owned the chain.
        return await TriggerAction(ActionType.Word, 0, wordId);
    }

    ItemId _shownItem; // Not given to the other person yet

    // The other person takes the item that is shown, e.g. the music crystal for Argim (MAIN.EXE 0x4714c, 0x472a8)
    void OnExecute(ExecuteEvent e)
    {
        if (_shownItem.IsNone || e.Unk1 != 0)
            return;

        var item = _shownItem;
        _shownItem = ItemId.None;
        Raise(new ChangeItemEvent(new TargetId(AssetType.PartyMember, _partyMemberId.Id), item, NumericOperation.SubtractAmount, 1));
    }

    // For actions that have no meaningful argument
    async AlbionTask<bool> TriggerAnyArgument(ActionType type)
    {
        foreach (var setId in new[] { _npc.EventSetId, _npc.WordSetId })
        {
            var set = setId.IsNone ? null : Assets.LoadEventSet(setId);
            if (set == null)
                continue;

            foreach (var x in set.Chains)
                if (set.Events[x].Event is ActionEvent action && action.ActionType == type)
                    return await TriggerAction(type, action.Block, action.Argument);
        }

        return false;
    }

    static ushort? FindActionChain(EventSet set, ActionType type, byte block, AssetId argument)
    {
        foreach (var x in set.Chains)
        {
            if (set.Events[x].Event is not ActionEvent action)
                continue;

            // Wildcards (RE docs/re/RE_STORY_ACTIONS.md): Block 255 = "any" (the field comment notes it),
            // and Argument with raw id 32000 (0x7D00) = "any". The matcher previously required exact
            // block+argument, so wildcard chains (e.g. the Tom endgame fallback) never fired.
            const int ArgumentWildcard = 32000;
            if (action.ActionType == type
                && (action.Block == block || action.Block == 255)
                && (action.Argument == argument || action.Argument.Id == ArgumentWildcard))
            {
                return x;
            }
        }

        return null;
    }

    async AlbionTask<bool> TriggerAction(ActionType type, byte small, AssetId argument) // Return true if a script was run for the action
    {
        var chainSource = _npc.EventSetId.IsNone ? null : Assets.LoadEventSet(_npc.EventSetId);
        ushort? eventIndex = null;

        if (chainSource != null)
            eventIndex = FindActionChain(chainSource, type, small, argument);

        if (eventIndex == null) // Fall back to the word set
        {
            chainSource = _npc.WordSetId.IsNone ? null : Assets.LoadEventSet(_npc.WordSetId);
            if (chainSource != null)
                eventIndex = FindActionChain(chainSource, type, small, argument);
        }

        if (eventIndex == null)
            return false;

        var triggerEvent = new TriggerChainEvent(
            chainSource,
            eventIndex.Value,
            new EventSource(chainSource.Id, TriggerType.Action));

        await RaiseA(triggerEvent);

        var action = (ActionEvent)chainSource.Events[eventIndex.Value].Event;
        await RaiseA(new EventVisitedEvent(chainSource.Id, action));
        return true;
    }
}

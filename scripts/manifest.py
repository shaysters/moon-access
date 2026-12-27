"""Writes loadstone-packages/: what the installer does. The games come in several places (all six in one Steam folder, or a
folder of their own from elsewhere), so the same steps are written once here and repeated for each place."""
import json, os
os.chdir(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..'))
G = '${gameDir}'
REMASTERS = [G + '/To the Moon (SerenityForge)', G + '/Minisode_1 (SerenityForge)', G + '/Minisode_2 (SerenityForge)', G]
OLD_MAIN = [G + '/To the Moon', G]
OLD_MINI = [G + '/Minisode_1/Sigmund Holiday Special 1', G + '/Minisode_2/Sigmund Holiday Special 2', G]
EXES = ['To the Moon.exe', 'To the Moon - Sigmund Minisode 1.exe', 'To the Moon - Sigmund Minisode 2.exe', 'Siggy - Holiday Special.exe', 'SigCorp Minisode 2.exe']
PAPERS = [{'from': 'MoonAccess-%s.md' % n, 'to': '%s/MoonAccess-%s.md' % (G, n)} for n in ('README', 'MANUAL', 'CHANGELOG')]

def keys(to):
    return [{'from': 'keys/%s.txt' % k, 'to': to, 'when': {'option': {'keys': k}}} for k in ('full', 'compact')]

def found(path, which):
    return {'fileExists': path, 'option': {'mods': ['both', which]}}

install, preserve, uninstall, settings, leftovers = [], [], [], [], []
for d in REMASTERS:
    plugins = d + '/BepInEx/plugins'
    # BepInEx that is there already, perhaps with other mods, is left as it is.
    core, door = ({'not': {'fileExists': d + f}} for f in ('/BepInEx/core/BepInEx.dll', '/winhttp.dll'))
    install.append({'step': 'extract-archive', 'when': found(d + '/UnityPlayer.dll', 'remaster'), 'routes':
        [{'from': 'remaster/BepInEx/core/**', 'to': d + '/BepInEx/core', 'when': core}] +
        [{'from': 'remaster/' + f, 'to': d + '/' + f, 'when': door} for f in ('winhttp.dll', 'doorstop_config.ini', '.doorstop_version')] +
        [{'from': 'remaster/BepInEx/plugins/**', 'to': plugins}, {'from': 'licenses/**', 'to': plugins + '/MoonAccess-licenses'}] + keys(plugins + '/MoonAccess.installer.txt') + PAPERS})
    settings.append(d + '/BepInEx/config/MoonAccess.settings.txt')
for d, main in [(d, True) for d in OLD_MAIN] + [(d, False) for d in OLD_MINI]:
    there = found(d + ('/mkxp.conf' if main else '/RGSS104E.dll'), '2011')
    routes = [{'from': '2011/moonaccess/**', 'to': d + '/moonaccess'}, {'from': 'licenses/Prism/**', 'to': d + '/moonaccess/licenses/Prism'}] + keys(d + '/moonaccess/installer.txt') + PAPERS
    if not main: routes.insert(1, {'from': '2011/MoonAccessStart.dll', 'to': d + '/MoonAccessStart.dll'})
    install.append({'step': 'extract-archive', 'when': there, 'routes': routes})
    # One line of the game's own start file: the game's file comes back when the mod goes.
    if main:
        install.append({'step': 'edit-ini', 'when': there, 'file': d + '/mkxp.conf', 'ops': [{'op': 'set', 'key': 'preloadScript', 'value': 'moonaccess/boot.rb'}]})
        preserve.append(d + '/mkxp.conf')
        uninstall.append({'step': 'edit-ini', 'when': {'fileContains': {'file': d + '/mkxp.conf', 'text': 'moonaccess/boot.rb'}}, 'file': d + '/mkxp.conf', 'ops': [{'op': 'remove-key', 'key': 'preloadScript'}]})
    else:
        install.append({'step': 'edit-ini', 'when': there, 'file': d + '/*.ini', 'ops': [{'op': 'set', 'section': 'Game', 'key': 'Library', 'value': 'MoonAccessStart.dll'}]})
        preserve.append({'path': d + '/*.ini', 'when': {'fileExists': d + '/RGSS104E.dll'}})
        uninstall.append({'step': 'edit-ini', 'when': {'fileContains': {'file': d + '/*.ini', 'text': 'MoonAccessStart.dll'}}, 'file': d + '/*.ini', 'ops': [{'op': 'set', 'section': 'Game', 'key': 'Library', 'value': 'RGSS104E.dll'}]})
    settings.append(d + '/moonaccess/settings.txt')
    leftovers += [d + '/moonaccess/' + f for f in ('log.txt', 'error.txt', 'keyboard.txt', 'keyboard.txt.new', 'update.txt', 'update.txt.new', 'voice/voice-error.txt')]
install.append({'step': 'expect', 'checks': [{'fileExists': G + '/MoonAccess-README.md',
    'message': 'None of the games you chose is in this folder. Choose the folder that has the game\'s own program in it, or, on Steam, the folder "To the Moon" with all the games in it.'}]})
uninstall.append({'step': 'delete-files', 'paths': list(dict.fromkeys(leftovers))})

mod = {
    'manifestVersion': 1, 'id': 'moon-access', 'name': 'Moon Access',
    'description': 'Makes To the Moon and both Sigmund Minisodes playable without sight, in the remaster and in the original 2011 version. Reads menus, conversations and signs through your screen reader, describes scenes, pictures and people, lists what is around you, guides you to it step by step or walks you there, and gives every puzzle, enemy scene and minigame a way to be played by ear. Speaks 14 languages.',
    'authors': ['Shaysters', 'Claude'], 'game': 'to-the-moon', 'platforms': ['windows'],
    'distributions': dict({'steam': 'supported'}, **{s: 'untested' for s in ('gog', 'epic', 'gamepass', 'itch', 'standalone')}),
    'channels': {'stable': {'source': 'release'}},
    'options': [
        {'id': 'mods', 'label': 'Which games do you want to play with the mod?', 'default': 'both', 'choices': [
            {'value': 'both', 'label': 'Both: every version found in this folder'},
            {'value': 'remaster', 'label': 'Only the remaster and its two Minisodes'},
            {'value': '2011', 'label': 'Only the original 2011 version and its two Minisodes'}]},
        {'id': 'keys', 'label': 'Which keyboard do you have? You can change this later in the mod\'s settings in the game (press m).', 'default': 'full', 'choices': [
            {'value': 'full', 'label': 'Full keyboard: Page Up, Page Down, Home and End go through what is around you'},
            {'value': 'compact', 'label': 'Compact keyboard: comma, period and the square brackets do it, for keyboards without those keys'}]}],
    'preserve': preserve, 'install': install, 'uninstall': uninstall, 'userData': list(dict.fromkeys(settings)),
    'launch': [{'step': 'open-url', 'when': {'distribution': 'steam'}, 'url': 'steam://rungameid/${steam.appId}'}] +
        [{'step': 'run', 'when': {'fileExists': G + '/' + e, 'not': {'distribution': 'steam'}}, 'program': G + '/' + e, 'cwd': G} for e in EXES],
    'packaging': {'artifacts': [{'file': '../dist/MoonAccess.zip'}]}}
game = {'manifestVersion': 1, 'kind': 'game', 'id': 'to-the-moon', 'name': 'To the Moon',
    'detect': {'steam': {'appId': 206440, 'dirName': 'To the Moon'},
        'markers': ['To the Moon (SerenityForge)/To the Moon.exe', 'To the Moon/To the Moon.exe'] + EXES},
    'userData': {'windows': '${localLow}/Serenity Forge/To the Moon'}}
for name, data in (('moon-access', mod), ('to-the-moon', game)):
    with open('loadstone-packages/%s.json' % name, 'w', encoding='utf-8', newline='\n') as f: f.write(json.dumps(data, indent=2, ensure_ascii=False) + '\n')
print(len(install), 'install steps')

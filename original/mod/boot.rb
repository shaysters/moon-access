# Loads the mod's parts, before any script of the game. mkxp runs this file itself (preloadScript in
# mkxp.conf); on RPG Maker XP's runtime our starter library runs it (original/xpstart). A file test.txt switches the test mode on.
moon_parts = ["core", "lang", "voice", "settings", "keys", "names", "world", "list", "sounds", "dangers", "crossing", "guide", "puzzles", "moles", "talk", "menus", "typing", "scenes", "answers", "updates"]
moon_test = File.exist?("moonaccess/test.txt") ? File.open("moonaccess/test.txt") { |f| f.read.strip } : nil
moon_parts.push("test") if moon_test
for moon_part in moon_parts
  moon_file = "moonaccess/#{moon_part}.rb"
  eval(File.open(moon_file, "rb") { |f| f.read }, TOPLEVEL_BINDING, moon_file)
  MoonAccess.start(moon_test) if moon_part == "core"
end

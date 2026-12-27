# Menus. Every frame we ask the screen that is open what is chosen, and say it when it changed. Reading
# the state, instead of hooking each key, also catches the mouse and choices the game makes by itself.
module MoonAccess
  module Menus
    extend Words
    @scene = nil
    @said = nil
    @title = nil

    class << self
      # The menu that is open, or nil.
      def place
        @scene
      end

      def tick
        place, line = look
        if place == nil
          @scene = @said = nil
          return
        end
        fresh = (@scene != place)
        return if !fresh and @said == line
        @scene = place
        @said = line
        first = (fresh and ["title", "Scene_Title", "Scene_Language"].include?(place) and Voice.news?) # it opened by itself, over news of an update
        Voice.say(fresh ? [heading(place), line].compact.join(" ") : line, !first)
      end

      # The screen's name and the line that is chosen, or nil when no menu is open.
      def look
        case $scene.class.to_s
        when "Scene_Map" then title
        when "Scene_Menu" then pause_menu
        when "Scene_Save", "Scene_Load" then [$scene.class.to_s, slot(MoonAccess.iv($scene, :@file_index))]
        when "Scene_End" then command(:@command_window)
        when "Scene_Title" then command(:@command_window)
        when "Scene_Options" then options
        when "Scene_Language" then language
        when "Scene_Credits" then ["Scene_Credits", t("Press <Escape> to go back.")]
        end
      end

      def heading(place)
        case place
        when "title" then t("Main menu.")
        when "Scene_Menu" then t("Pause menu.")
        when "Scene_Save" then t("Save the game.")
        when "Scene_Load" then t("Load a game.")
        when "Scene_End" then t("Quit?")
        when "Scene_Title" then t("Main menu.")
        when "Scene_Options" then t("Options menu") + "."
        when "Scene_Language" then t("Choose a language.")
        when "Scene_Credits" then t("Credits") + "."
        end
      end

      # The first game's main menu is not a menu but a map of pictures (map 9): switch 2 is "Title screen
      # ready", variable 3 is "Scene Cursor Position", moved by its own events with left and right.
      def title
        return nil if $moon_game != "main" or $game_map.map_id != 9 or !$game_switches[2]
        names = [t("Begin"), t("Load"), t("Exit"), t("Language")]
        spot = $game_variables[3]
        ["title", names[spot] ? "#{names[spot]}. #{of(spot + 1, 4)}" : nil]
      end

      def command(name)
        window = MoonAccess.iv($scene, name)
        return nil if window == nil or window.disposed?
        items = MoonAccess.iv(window, :@commands)
        return nil if window.index < 0
        [$scene.class.to_s, "#{items[window.index]}. #{of(window.index + 1, items.size)}"]
      end

      # Window_Options draws its lines without keeping them (OPTIONS MENU, drawn by draw_item).
      def options
        window = MoonAccess.iv($scene, :@options_window)
        return nil if window == nil or window.disposed?
        items = [t("Change window mode"), $bgm_playing ? t("Audio: on") : t("Audio: off"), t("Credits"), t("Back to menu")]
        ["Scene_Options", "#{items[window.index]}. #{of(window.index + 1, 4)}"]
      end

      def language
        window = MoonAccess.iv($scene, :@window)
        return nil if window == nil or window.disposed?
        ["Scene_Language", "#{window.native_name(window.index)}. #{of(window.index + 1, LANGUAGES.size)}"]
      end

      # A save: its number, the time played and when it was made, as Window_SaveFile draws them.
      def slot(index)
        windows = MoonAccess.iv($scene, :@savefile_windows)
        return nil if index == nil or windows == nil or windows[index] == nil
        window = windows[index]
        name = index == 3 ? t("Autosave") : tf("File {0}", index + 1)
        return "#{name}, #{t('empty')}. #{of(index + 1, 4)}" if !MoonAccess.iv(window, :@file_exist)
        seconds = MoonAccess.iv(window, :@total_sec)
        saved = MoonAccess.iv(window, :@time_stamp)
        day = Lang.code == "en" ? "#{saved.strftime('%B')} #{saved.day}" : saved.strftime("%Y-%m-%d")
        "#{name}. #{tf('Played {0}.', time(seconds))} #{tf('Saved {0}, {1}.', day, saved.strftime('%H:%M'))} #{of(index + 1, 4)}"
      end

      def time(seconds)
        hours = seconds / 3600
        minutes = seconds / 60 % 60
        parts = []
        parts.push(tn(hours, "{0} hour", "{0} hours", hours)) if hours > 0
        parts.push(tn(minutes, "{0} minute", "{0} minutes", minutes)) if minutes > 0 or hours == 0
        parts.join(" ")
      end

      # The pause menu (GUBID): tabs on top, their list, and Save, Load and Exit Game below.
      def pause_menu
        tabs = MoonAccess.iv($scene, :@tabs)
        return command(:@command_window) if tabs == nil # the Minisodes keep RPG Maker's own menu
        return nil if tabs.disposed?
        options = MoonAccess.iv($scene, :@options)
        status = MoonAccess.iv($scene, :@status)
        line = nil
        if tabs.active
          line = entry(tabs)
        elsif options.active
          line = entry(options)
        elsif status.active
          actor = $game_party.actors[status.index]
          line = "#{actor.name}. #{bio(actor)} #{of(status.index + 1, $game_party.actors.size)}" if actor
        else
          for list in [MoonAccess.iv($scene, :@notes), MoonAccess.iv($scene, :@items)]
            line = thing(list) if list and list.active
          end
        end
        ["Scene_Menu", line]
      end

      def entry(window)
        items = MoonAccess.iv(window, :@commands)
        return nil if window.index < 0
        "#{items[window.index]}. #{of(window.index + 1, items.size)}"
      end

      def bio(actor)
        text = respond_to?(:txt, true) ? txt(:menu_bio)[actor.id] : nil
        text.to_s
      end

      def thing(list)
        all = MoonAccess.iv(list, :@data)
        item = all[list.index]
        return t("Empty.") if all.empty? or item == nil
        name = item.name.split(respond_to?(:txt, true) ? txt(:menu_note_sep) : ":", 2)[-1].strip
        many = $game_party.item_number(item.id)
        "#{name}#{many > 1 ? ', ' + many.to_s : ''}. #{item.description} #{of(list.index + 1, all.size)}"
      end
    end
  end
end

MoonAccess.on_tick("menus") { MoonAccess::Menus.tick }

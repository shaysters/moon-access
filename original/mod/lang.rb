# What the mod itself says, in the player's language. The English sentence in the code is the key; the files in
# moonaccess/lang are the remaster mod's own ("English = other language", {0} where a name or number goes), so both
# mods say the same. A line that is missing is said in English. The game's own text never comes through here.
# Words after "|" in a key tell two meanings of an English word apart, and are never said.
#
# t("...")            a whole text, or a name
# tf("{0} ...", a)    a text with names or numbers in it
# tn(n, one, many, a) a text about a number of things; "many" is the key
# k("...")            a name the code compares or keeps: it stays English, and t translates it when it is said
# tools/LangKeys.py finds these calls and checks that every language has the line.
module MoonAccess
  module Lang
    # [code, own name]; in the order of the remaster's list.
    ALL = [["en", "English"], ["de", "Deutsch, German"], ["es", "Español, Spanish"], ["fr", "Français, French"],
           ["it", "Italiano, Italian"], ["ko", "한국어, Korean"], ["pl", "Polski, Polish"], ["pt", "Português do Brasil, Brazilian Portuguese"],
           ["ru", "Русский, Russian"], ["sk", "Slovenčina, Slovak"], ["tr", "Türkçe, Turkish"], ["zh", "简体中文, Chinese"],
           ["uk", "Українська, Ukrainian"], ["ja", "日本語, Japanese"]]
    BAR = [0xC2, 0xA6].pack("C*") # between the forms of a number
    @code = "en"
    @lines = {}
    @missing = {}

    class << self
      # The mod's own choice, or the game's language. Only the first game has others (its script TTMTranslator).
      def wanted
        own = Settings.value("language")
        return ALL[own - 1][0] if own > 0 and ALL[own - 1]
        return "en" if $moon_game != "main" or $translator == nil
        code = $translator.code.to_s[0, 2]
        ALL.any? { |one| one[0] == code } ? code : "en"
      end

      def code
        want = wanted
        use(want) if want != @code
        @code
      end

      def use(code)
        @code = code
        @lines = {}
        @missing = {}
        return if code == "en"
        path = MoonAccess::DIR + "lang/#{code}.txt"
        return MoonAccess.log("ERROR no file for the language #{code}") if !File.exist?(path)
        for line in MoonAccess.utf8(File.open(path, "rb") { |f| f.read }).split("\n")
          next if line[0, 1] == "#" or (at = line.index(" = ")) == nil
          @lines[line[0, at]] = line[at + 3, line.size].strip
        end
        MoonAccess.log("[Lang] #{code}, #{@lines.size} lines")
      end

      def line(key)
        return nil if code == "en"
        # Spaces at either end join two sentences: they are not in the file, and stay.
        bare = MoonAccess.utf8(key.strip)
        text = @lines[bare]
        if text != nil and text != ""
          return text if bare.size == key.size
          return key[/\A\s*/] + text + key[/\s*\z/]
        end
        if !@missing[bare]
          @missing[bare] = true
          MoonAccess.log("[Lang] #{@code} has no line for '#{bare}'")
        end
        nil
      end

      def english(key)
        at = key.index("|")
        at ? key[0, at] : key
      end

      def fill(text, args)
        text.gsub(/\{(\d+)\}/) { MoonAccess.utf8(args[$1.to_i].to_s) }
      end

      def t(key)
        key = MoonAccess.utf8(key.to_s)
        key == "" ? "" : line(key) || english(key)
      end

      def tf(key, *args)
        fill(line(key) || english(key), args)
      end

      def tn(n, one, many, *args)
        text = line(many)
        return fill(english(n == 1 ? one : many), args) if text == nil
        forms = text.split(MoonAccess.utf8(BAR))
        # line has put the spaces at both ends of the key around the whole line, not around each form.
        fill(many[/\A\s*/] + forms[[form(n), forms.size - 1].min].strip + many[/\s*\z/], args)
      end

      def form(n)
        ten = n % 10
        hundred = n % 100
        few = (ten.between?(2, 4) and !hundred.between?(12, 14))
        case @code
        when "ru", "uk" then ten == 1 && hundred != 11 ? 0 : few ? 1 : 2
        when "pl" then n == 1 ? 0 : few ? 1 : 2
        when "sk" then n == 1 ? 0 : n.between?(2, 4) ? 1 : 2
        when "fr", "pt" then n <= 1 ? 0 : 1
        when "ko", "ja", "zh" then 0
        else n == 1 ? 0 : 1
        end
      end

      # The first letter as a capital. The old Rubies only know those of English.
      def cap(text)
        text = MoonAccess.utf8(text.to_s)
        first = text.unpack("U")[0]
        return text if first == nil
        big = capital(first)
        big == first ? text : [big].pack("U") + MoonAccess.utf8(text.unpack("U*")[1..-1].pack("U*"))
      end

      def capital(c)
        case c
        when 0x69 then code == "tr" ? 0x130 : 0x49
        when 0x61..0x7A, 0xE0..0xF6, 0xF8..0xFE, 0x430..0x44F then c - 32
        when 0x450..0x45F then c - 80
        when 0x131 then 0x49
        when 0x100..0x137, 0x14A..0x177, 0x490..0x4FF then c % 2 == 1 ? c - 1 : c
        when 0x139..0x148, 0x179..0x17E then c % 2 == 0 ? c - 1 : c
        else c
        end
      end

      ENDS = [0x2E, 0x21, 0x3F, 0x2026, 0x3002, 0xFF01, 0xFF1F] # . ! ? and their sisters

      # A text that already ends its sentence.
      def ends?(text)
        ENDS.include?(text.to_s.unpack("U*")[-1])
      end

      # About how long a text takes to say. A Chinese, Japanese or Korean character is a whole syllable or more.
      def seconds(text)
        letters = 0.0
        for c in text.to_s.unpack("U*")
          letters += c < 0x3040 ? 1 : c <= 0x30FF ? 2 : c.between?(0x3400, 0x9FFF) ? 3 : c.between?(0xAC00, 0xD7A3) ? 2.5 : 1
        end
        letters / 15.0
      end
    end
  end

  # For every part that says something.
  module Words
    def t(key)
      Lang.t(key)
    end

    def tf(key, *args)
      Lang.tf(key, *args)
    end

    def tn(n, one, many, *args)
      Lang.tn(n, one, many, *args)
    end

    def k(key)
      key
    end

    # "3 of 12.", after an item of a list.
    def of(at, count)
      Lang.tf("{0} of {1}.", at, count)
    end
  end
end

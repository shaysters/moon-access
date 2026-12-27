# The guide says each stretch of the way as the player walks it, stops the player at every turn, and finds a
# new way when they leave it. The walker (F) is the guide with the mod holding the arrow keys.
module MoonAccess
  # Someone who strolls about stands still once the guide has brought the player to them, until the player has walked
  # on. A sighted player sees them step away and turns with them; a blind player hears "You are facing it", and by the
  # time Enter is down there is nobody there. Only a person's own stroll is held: never a route a scene gives them, and
  # never a walk made once, which can carry the story. And only while the player has control.
  module Company
    class << self
      # The player is one step away (at: nil), or there (at: where they stand).
      def keep(entry, at)
        return if entry.square or entry.kind != :person or entry.rides or !Settings.on?("peoplewait")
        @told = false if !@who.equal?(entry.event)
        @who = entry.event
        @map = $game_map.map_id
        @from = at
      end

      def still?(event)
        return false if @who == nil or !@who.equal?(event) or event.move_route_forcing
        if MoonAccess.iv(event, :@move_type) == 3
          route = MoonAccess.iv(event, :@move_route)
          return false if route == nil or !route.repeat
        end
        return false if !stays?
        if !@told
          @told = true
          MoonAccess.log("[Company] event #{event.id} stands still at #{event.x}, #{event.y}") if MoonAccess.tests
        end
        true
      end

      def stays?
        with = (Settings.on?("peoplewait") and World.map? and $game_map.map_id == @map and (@from ? World.here == @from : Guide.leads_to?(@who)))
        return World.control? if with
        MoonAccess.log("[Company] event #{@who.id} walks on") if @told and MoonAccess.tests
        @who = nil
        false
      end
    end
  end

  module Guide
    extend Words
    @on = false
    @hold = 0
    @explained = 0

    class << self
      attr_reader :on, :replans, :arrived, :routes, :asked, :goal, :halts, :led_back
      attr_accessor :path, :offer, :stay_at_goal # stay_at_goal: the route check wants to end on the goal itself

      def count(n)
        tn(n, "{0} step.", "{0} steps.", n)
      end

      def refuse?(entry)
        return false if !entry.watch_only?
        Voice.say(tf("{0} is out of reach. You can only look.", t(entry.name)))
        true
      end

      # ---- The whole way in one go (N) ----

      def review(entry)
        return if refuse?(entry)
        name = t(entry.name)
        path = Routes.new(World.here, $game_player.direction).path(entry.stand)
        return Voice.say(tf("{0}. No way there from here.{1}", name, List.hint)) if path == nil or entry.steps < 0
        return Voice.say("#{name}. #{at_goal(entry, t('You are there'))}") if path.empty?
        legs = Routes.legs(path).collect { |d, n, note| World.steps(n, d) + Routes.note(note) }.join(", ")
        last = ""
        if entry.stand != entry.tile and !entry.rides
          d = World.way(entry.stand, entry.tile)
          last = path[-1].facing == d ? t("It is then straight ahead.") : tf("It is then {0}.", World.side(d))
        end
        Voice.say("#{name}. #{legs}. #{count(path.size)} #{warning(path)}#{last}")
      end

      # Scenes the way sets off that it could not go around.
      def warning(path)
        names = []
        for event in Routes.crosses(path)
          kind, name = Info.classify(event)
          name = kind == :story ? t("a story trigger") : name && t(name)
          names.push(name) if name and !names.include?(name)
        end
        names.empty? ? "" : tf("The only way crosses {0}. ", names.join(t(" and ")))
      end

      # ---- Guided walking (G) ----

      def toggle(entry)
        return stop(t("Guide off.")) if @on
        return Voice.say(List.nothing) if entry == nil
        start(entry)
      end

      # walked: the walker holds the keys. sure: the player knows what the way crosses. intro: said first, on the way
      # back to a safe square.
      def start(entry, walked = false, sure = true, intro = nil)
        @arrived = @asked = false
        Walker.off if !walked
        return false if refuse?(entry)
        @goal = entry
        @map = $game_map.map_id
        @replans = 0
        @hold = 0
        name = t(entry.name)
        plan(true)
        if @path == nil
          Voice.say(tf("{0}. No way there from here.{1}", name, List.hint))
          return false
        end
        Company.keep(entry, @path.empty? ? @tile : nil) if @path.size <= 1
        if @path.empty?
          @arrived = true
          there = proc { "#{name}. #{at_goal(entry, t('You are there'))}" }
          walked ? Walker.arrive(entry, there) : Voice.say(there.call)
          return true
        end
        warn = warning(@path)
        if walked and !sure and warn != ""
          # Starting a scene is the player's own choice, so it is not walked into on the first press.
          @asked = true
          Voice.say(tf("{0}. {1}<press F> again to walk there anyway.", name, warn))
          return false
        end
        @on = true
        @control = true
        @say_leg = @off_route = @no_way_said = @offer = @halt = false
        @still = @halt_again = 0
        @no_way = nil
        @hold = $game_player.direction if Crossing.waiting # a key still down from before
        @touch = (!entry.square and entry.stand == entry.tile and World.touch?(entry.event))
        remember
        passing = walked && Crossing.waiting ? Crossing.passing : ""
        if intro
          text = "#{intro} #{tf('Now back to a safe square, {0}', count(@path.size))} #{walked ? passing : now}"
          Voice.direction(text)
          Dangers.let_speak(text)
        else
          Voice.say(walked ? "#{tf('Walking to {0}, {1}', name, count(@path.size))} #{warn}#{passing}" : "#{tf('Guiding to {0}, {1}', name, count(@path.size))} #{warn}#{now}")
        end
        true
      end

      def stop(say = nil)
        return if !@on
        @on = @halt = @offer = false
        @hold = 0
        Crossing.reset
        Walker.off
        MoonAccess.log("[Guide] stopped: #{say || 'silently'}") if MoonAccess.tests
        Voice.say(say) if say
      end

      # The key to press now, 0 for none.
      def wanted
        @on && !@halt && @path && !@path.empty? && !Crossing.waiting ? @path[0].dir : 0
      end

      # Which way the way goes on from here, or 0.
      def heading
        @on && @path && !@path.empty? ? @path[0].dir : 0
      end

      # On its way to this one.
      def leads_to?(event)
        @on and !@goal.square and @goal.event.equal?(event)
      end

      # What the player has to do next.
      def now
        return "" if !@on
        return tf("No way to {0} right now.", t(@goal.name)) if @path == nil
        Crossing.going ? tf("Go {0}.", World.toward(@path[0].dir)) : leg
      end

      def again
        if Walker.on and @path
          name = t(@goal.name)
          n = @path.size
          return Voice.say(tn(n, "Walking {0} step left to {1}.", "Walking {0} steps left to {1}.", n, name)) if !Crossing.waiting
          Voice.say("#{Crossing.passing} #{tn(n, '{0} step left to {1}.', '{0} steps left to {1}.', n, name)}")
        else
          Voice.say(@path && !Crossing.going ? "#{now} #{count(@path.size)}" : now)
        end
      end

      def plan(fresh)
        place = @goal.square ? @goal.tile : [@goal.event.x, @goal.event.y]
        # The goal may have moved, and another side of it may be nearer now.
        if !@goal.square and @goal.spot == nil and @place and @place != place and @goal.equal?(@placed)
          @goal.tile = place
          @goal.events = [@goal.event]
        end
        @place = place
        @placed = @goal
        routes = @routes = Routes.new(World.here, $game_player.direction)
        List.find_stand(@goal, routes)
        @tile = World.here
        @path = @goal.steps < 0 ? nil : routes.path(@goal.stand)
        Crossing.set_out(@path, @tile, fresh)
      end

      def leg
        legs = Routes.legs(@path)
        return "" if legs.empty?
        return t("Wait.") if Crossing.waiting
        d, n, note = legs[0]
        gate = Crossing.next_wait(@path)
        if gate > 0 and gate <= n
          d, n, note = Routes.legs(@path[0, gate])[0]
          return tf("{0}{1}, then wait.", World.steps(n, d), Routes.note(note))
        end
        first = MoonAccess.cap(World.steps(n, d) + Routes.note(note))
        legs.size > 1 ? tf("{0}, then {1}.", first, World.toward(legs[1][0])) : tf("{0}, then you are there.", first)
      end

      def at_goal(entry, start)
        name = t(entry.name)
        if entry.rides
          s = (Riders.round(entry.event) / 5).ceil * 5
          return tf("You are on the way {0} goes round. Wait here: they come through this square.", name) if s == 0
          return tn(s, "You are on the way {0} goes round. Wait here: they come through this square within {1} second.",
                    "You are on the way {0} goes round. Wait here: they come through this square within {1} seconds.", name, s)
        end
        return tf("{0} has just walked on. <press G> to be guided there.", name) if walked_off?(entry)
        return tf("{0}. You are on it.", start) if entry.stand == entry.tile
        d = World.way(entry.stand, entry.tile)
        return tf("{0}. Walk {1} into it.", start, World.toward(d)) if World.touch?(entry.event)
        $game_player.direction == d ? tf("{0}. You are facing it.", start) : tf("{0}. Press {1} to face it.", start, World.key_name(d))
      end

      # Someone who walks about is not where the way was planned to any more.
      def walked_off?(entry)
        entry.kind == :person and !entry.square and !entry.rides and entry.spot == nil and [entry.event.x, entry.event.y] != entry.tile
      end

      # The spot stays while its event waits on its page; anything else while it is of use.
      def present?
        return true if @goal.square
        event = $game_map.events[@goal.event.id]
        return false if event == nil or !World.alive?(event)
        @goal.spot ? World.page_number(event) == @goal.spot : Info.classify(event) != nil
      end

      def finish(walked)
        goal = @goal
        if @on and walked_off?(goal)
          replan
          if @path == nil or !@path.empty?
            @hold = walked if walked != 0 and (@path == nil or @path[0].dir != walked)
            @say_leg = true
            return
          end
        end
        Company.keep(goal, World.here)
        @arrived = true
        @on = @halt = @offer = false
        Crossing.reset
        # Somebody walked up to the player, or a scene put them there: whatever key is down now ends here, too.
        @hold = walked if walked != 0
        @hold = $game_player.direction if @hold == 0
        MoonAccess.log("[Guide] arrived at #{World.here.inspect}") if MoonAccess.tests
        return if lead_back(goal, Walker.on)
        there = proc { there(goal) }
        Walker.on ? Walker.arrive(goal, there) : say(there.call)
      end

      def there(goal)
        if goal.square
          safe = tf("You reached {0}, and you are safe here.", @back_name) # "Go" may have cut off that it was reached
          Dangers.let_speak(safe, safe)
          return safe
        end
        there = keep = at_goal(goal, tf("Arrived at {0}|start of a sentence", t(goal.name)))
        if goal.kind == :thing and Dangers.lane?(World.here)
          left = (Dangers.traffic.free_until(World.here, 0) / Dangers.rate).floor
          # First of all: said last, "in 5 seconds" was only heard when they were over, and the enemy was there.
          there = (left.between?(1, 14) ? tn(left, "An enemy comes past here in {0} second. ", "An enemy comes past here in {0} seconds. ", left) : t("An enemy comes past here. ")) + there
        end
        Dangers.let_speak(there, keep)
        there
      end

      # Spoken by the guide as the player walks. leg: only of use to somebody holding the keys.
      def say(text, urgent = false, leg = false)
        return if leg and Walker.on
        Dangers.put_off if urgent
        Voice.direction(text, urgent)
      end

      # ---- Back to safety ----
      # Some hearts and mementos lie where an enemy walks, at the end of a dead end. A player who hears that to its end
      # and then chooses where to go is hit. So the guide leads straight on, to the last safe square of the way there.

      def remember
        if @safe_map != @map
          @safe_map = @map
          @safe = nil
        end
        @safe = @tile if !Dangers.lane?(@tile)
      end

      # The safe square the guide is leading back to now.
      def back
        @on && @goal.square ? @goal : nil
      end

      # On the way back the player has chosen something else already: G and F lead there, and do not stop the guide.
      def other(chosen)
        back && chosen && !chosen.events.any? { |event| event.id == @back_from } ? chosen : nil
      end

      def lead_back(goal, walked)
        here = World.here
        return false if @stay_at_goal or !@touch or goal.square or goal.kind != :thing or @safe_map != @map or @safe == nil or @safe == here
        return false if !Dangers.lane?(here) or Dangers.traffic.free_until(here, 0) > 15 * Dangers.rate
        path = Routes.new(here, $game_player.direction).path(@safe)
        return false if path == nil or !path.size.between?(1, 40)
        @back_from = goal.event.id
        @back_name = t(goal.name)
        @led_back = (@led_back || 0) + 1
        entry = Entry.new(:story, k("Safe square"), nil, @safe)
        entry.square = true
        start(entry, walked, true, tf("Arrived at {0}.", @back_name))
      end

      # ---- A zombie to shoot on the way (map 129) ----

      # Stand still until it is shot; "Shoot right" comes from Dangers. A key still down stops the player too.
      def halt?
        halt = false
        clock = Dangers.clock
        if Dangers.shooting? and @path and !@path.empty? and !Crossing.waiting and !Crossing.going and !Dangers.lane?(World.here)
          d = @path[0].dir
          leg = 0
          leg += 1 while leg < @path.size and @path[leg].dir == d
          # More keep coming, so not for ever; but never on into one that is right there.
          close = Dangers.to_shoot?(d, 1)
          stood = @halt ? (clock - @halt_since) / Dangers.rate : 0
          Dangers.too_many if stood > 3
          @halt_again = clock + (2 * Dangers.rate).to_i if stood > 25 or (stood > 8 and !close)
          halt = ((close and stood <= 25) or (clock >= @halt_again and (Dangers.to_shoot?(d, leg) or Dangers.gets_up?(@path))))
        end
        if halt and !@halt
          @halt_since = clock
          @halts = (@halts || 0) + 1
          @hold = @path[0].dir
          MoonAccess.log("[Guide] stops at #{World.here.inspect} for a zombie ahead") if MoonAccess.tests
        elsif @halt and !halt
          MoonAccess.log("[Guide] goes on at #{World.here.inspect} after #{(clock - @halt_since) / 40.0} s") if MoonAccess.tests
          @halt = false
          say(leg_or_nothing, false, true)
        end
        @halt = halt
      end

      def leg_or_nothing
        @path ? leg : ""
      end

      # ---- The keys ----

      # "Go" can come while the player still holds the key that brought them here. If that is the way on, they walk on.
      def walk_on
        @hold = 0 if @path and !@path.empty? and @path[0].dir == @hold
      end

      # The held key is let through again once it was let go, or another one is pressed (Input.dir4).
      def held(d)
        if @hold != 0
          if d == @hold and World.control?
            return 0 if !$game_player.moving?
          elsif d != @hold
            @hold = 0
          end
        end
        d
      end

      # ---- Following ----

      def steps_of(path)
        path && path.collect { |s| [s.dir, s.to] }
      end

      def replan
        @replans += 1
        before = steps_of(@path)
        plan(false)
        @no_way = nil if @path
        @no_way ||= Dangers.clock if @path == nil
        # A key still down from before a turn stays stopped, unless the new way goes on in that direction. Let go of
        # here, it carried the player on past the turn when someone strolled into the way.
        walk_on
        before != steps_of(@path)
      end

      def tick
        return if !@on
        return stop if !World.map? or $game_map.map_id != @map
        here = World.here
        # The game is moving the player on: over a slope, a gap, a doorway.
        if @path and !@path.empty? and @path[0].carries?
          step = @path[0]
          if here == step.to and !$game_player.moving?
            @tile = here
            @control = true
            return advance
          end
          return @control = false if !World.control? and (here == step.on or here == step.from)
          return if here == step.on and here != step.from
          return if here == step.to
        end
        return @control = false if !World.control?
        if !@control
          # A scene ended. It may have moved the player or the goal.
          return if $game_player.moving?
          @control = true
          return gone if !present?
          replan
          return finish(0) if @path and @path.empty?
          @say_leg = !(@goal.square and Crossing.waiting) # picked up, and the way back has just been said
        end
        if here != @tile
          moved = World.way(@tile, here)
          on_route = @path && !@path.empty? && here == @path[0].to
          @tile = here
          remember
          if on_route
            advance
            return if !@on
          else
            say(t("Off the route."), false, true) if !@off_route and @path
            @off_route = true
            replan
            return finish(moved) if @path and @path.empty?
          end
        end
        return if halt?
        around_spikes
        return if !@on
        Crossing.tick
        return if !@on
        if $game_player.moving?
          @still = 0
          return
        end
        @still += 1
        if @still % 16 == 0
          return gone if !present?
          World.fresh
          if @path == nil or (!@goal.square and [@goal.event.x, @goal.event.y] != @place) or !still_open?
            kept = Crossing.keep
            changed = replan
            # Still waiting: the wait goes on. Starting it again each time a zombie strolled across the way
            # threw the search for a gap away and said "New way. Wait." twice a second.
            changed = false if kept and @path and !@path.empty? and Crossing.keep(kept)
            if @path == nil
              # An enemy or a passer-by in a narrow place moves on by itself: only a way that stays shut is news.
              if !@no_way_said and Dangers.clock - @no_way > 48
                say(tf("No way to {0} right now.", t(@goal.name)))
                @no_way_said = true
              end
            elsif @path.empty?
              return finish(0)
            else
              @no_way_said = false
              @say_leg = true if changed
            end
          end
        end
        if (@off_route or @say_leg) and @path and !@path.empty? and @still > 8
          say(tf("New way. {0}{1}", leg, @offer ? t(" <F> walks on.") : ""), false, true)
          @off_route = @say_leg = @offer = false
        end
      end

      # Spikes come up three squares ahead of whoever steps on a hidden place (main game, map 63), or somewhere else
      # once they have sprung. The way on is planned around them at once, with the player still walking.
      def around_spikes
        return if Dangers::Throwers.state != nil # first out of the way of what comes
        spikes = Dangers.spikes
        return if spikes == @spikes and @spikes_path.equal?(@path)
        @spikes = spikes
        @spikes_path = @path
        return if spikes.empty? or @path == nil or @path.empty? or @path[0].carries? or !@path.any? { |step| spikes.include?(step.on) }
        walked = @path[0].dir
        changed = replan
        @spikes_path = @path
        return if !changed or @path == nil or @path.empty?
        return if @path[0].dir == walked and !@path[0, 3].any? { |step| step.dir != walked }
        @hold = walked if @path[0].dir != walked and !Crossing.waiting
        say(leg, true, true)
      end

      def gone
        return finish(0) if @goal.spot
        stop
        Voice.direction(tf("{0} is gone. Guide off.", t(@goal.name))) # after the news of what became of it
      end

      # Nobody has walked into the way.
      def still_open?
        tile = World.here
        # Who strolls about further on has moved by the time a waiting player may go.
        for step in @path[0, Crossing.waiting ? 3 : 12]
          return true if step.carries?
          return false if step.from != tile or !World.way_open?(step.from, step.dir)
          tile = step.to
        end
        true
      end

      def advance
        walked = @path.shift.dir
        Company.keep(@goal, nil) if @path.size == 1
        return finish(walked) if @path.empty?
        if Crossing.advanced(@path)
          @hold = walked if Crossing.waiting
          return
        end
        over = Crossing.over
        Crossing.passed if over
        if @path[0].dir != walked
          @hold = walked
          say(leg, Crossing.going, true) # between enemies it cannot wait for news
        elsif over
          say(leg, false, true)
        end
      end
    end
  end

  # F: walks the player along the guide's way. It never talks, opens, takes or pushes: the last key is the
  # player's. Any arrow key takes over.
  module Walker
    extend Words
    @on = false
    @face = 0

    class << self
      attr_reader :on, :taken

      def toggle(entry)
        other = Guide.other(entry)
        return start(other, true) if other
        if @on
          off
          Guide.stop
          return Voice.say(t("Stopped walking."))
        end
        return start(Guide.back, true) if Guide.back
        return Voice.say(List.nothing) if entry == nil
        id = [$game_map.map_id, entry.id, World.here]
        start(entry, @sure == id)
        @sure = Guide.asked ? id : nil
      end

      def start(entry, sure)
        Guide.stop
        @on = true
        @up = @take = @talk = false
        @face = 0
        @lost = @stuck = nil
        @on = false if !Guide.start(entry, true, sure)
      end

      def off
        @on = false
        @face = 0
      end

      # The player walks from here on, with the guide.
      def hand_over(why)
        return if !@on
        off
        @taken = (@taken || 0) + 1
        Crossing.new_walker # a person needs other gaps than the walker
        MoonAccess.log("[Walker] handed over: #{why || 'silently'}") if MoonAccess.tests
        Voice.say("#{why} #{Guide.now}#{t(' <F> walks on.')}") if why
      end

      # Called where the game asks for the arrow keys.
      def keys(pressed)
        return pressed if !@on
        if pressed == 0
          @up = true
        elsif @up
          @take = true
          return pressed
        end
        return Guide.wanted if @face == 0
        World.fresh
        World.open?(World.here, @face) ? 0 : @face # whoever stood there walked off: the key would now take a step
      end

      # The way is done: turn to the item, then say where the player is.
      def arrive(entry, there)
        @there = there
        d = entry.stand == entry.tile || entry.rides ? 0 : World.way(entry.stand, entry.tile)
        World.fresh
        if d == 0 or World.here != entry.stand or $game_player.direction == d or World.open?(entry.stand, d) or
           World.at(World.step(entry.stand, d)).any? { |event| World.touch?(event) }
          return said
        end
        @face = d
        @until = Dangers.clock + 40
      end

      def said
        off
        Voice.direction(@there.call)
      end

      def tick
        return if !@on
        return off if !World.map?
        clock = Dangers.clock
        if @take
          @take = false
          return @face != 0 ? said : hand_over(t("You walk."))
        end
        if @face != 0
          @until = clock + 40 if $game_player.moving?
          World.fresh
          said if $game_player.direction == @face or clock > @until or World.open?(World.here, @face)
          return
        end
        return off if !Guide.on
        # A scene: when it is over, the player decides how to go on. Doorways and gaps that move the player on take the
        # keys away for a moment only.
        if !World.control?
          @lost ||= clock
          @talk = true if $game_temp.message_window_showing
          @stuck = nil
          return
        end
        if @lost
          scene = @talk || clock - @lost > 60
          @lost = @talk = nil
          if scene
            Guide.offer = true
            return hand_over(nil)
          end
        end
        if World.here != @at or Guide.wanted == 0 or $game_player.moving?
          @at = World.here
          @stuck = nil
        elsif @stuck == nil
          @stuck = clock
        elsif clock - @stuck > 120
          @stuck = nil
          hand_over(t("Something keeps you from walking on."))
        end
      end
    end
  end

  # What stops a step: said once for each time the key is pressed.
  module Bumps
    extend Words
    @last = nil

    class << self
      def tried(d)
        here = World.here
        if d == 0
          @last = nil
          return
        end
        return if @last == [here, d]
        World.fresh
        return if World.open?(here, d)
        @last = [here, d]
        return if !Settings.on?("bumps") or Walker.on
        to = World.step(here, d)
        return Voice.say(t("Edge of the map.")) if !$game_map.valid?(to[0], to[1])
        return if Pushes.all[to]
        blockers = World.blockers(to)
        return Voice.say(t("Wall.")) if blockers.empty?
        # What blocks can be a nameless tile with the thing itself drawn over it: the barrier around a memento.
        name = name(blockers[0])
        World.at(to).each { |event| name ||= name(event) if World.alive?(event) }
        Voice.say(name ? tf("{0} in the way.", t(name)) : t("Something in the way."))
      end

      def name(event)
        kind, name = Info.classify(event)
        name || List.person(event) || Names.object(World.graphic(event))
      end
    end
  end
end

MoonAccess.on_install("company") do
  class ::Game_Event
    alias moon_company_random move_type_random
    alias moon_company_toward move_type_toward_player
    alias moon_company_custom move_type_custom
    def move_type_random
      moon_company_random if !MoonAccess::Company.still?(self)
    end

    def move_type_toward_player
      moon_company_toward if !MoonAccess::Company.still?(self)
    end

    def move_type_custom
      moon_company_custom if !MoonAccess::Company.still?(self)
    end
  end
end

MoonAccess.on_install("walking") do
  module ::Input
    class << self
      alias moon_dir4 dir4
      def dir4
        d = moon_dir4
        MoonAccess.guard("walking keys") do
          if MoonAccess::World.control? and !$game_player.moving?
            d = MoonAccess::Walker.keys(d)
            d = MoonAccess::Guide.held(d) if !MoonAccess::Walker.on
            MoonAccess::Bumps.tried(d)
          end
        end
        d
      end
    end
  end
end

MoonAccess.on_tick("keys") do
  for moon_key in MoonAccess::Keys.pressed
    if $scene.class.to_s == "Scene_Name"
      next # they are letters there
    elsif moon_key == "m"
      MoonAccess::Settings.run
    elsif MoonAccess::Puzzle.playing?
      MoonAccess::Puzzle.key(moon_key)
    elsif MoonAccess::World.control?
      MoonAccess::List.key(moon_key) if MoonAccess::Menus.look == nil
    elsif moon_key == "k"
      MoonAccess::Talk.again
    elsif MoonAccess::World.map? and (moon_key == "next" or moon_key == "previous")
      MoonAccess::List.look_around(moon_key == "next" ? 1 : -1)
    end
  end
end
MoonAccess.on_tick("guide") do
  MoonAccess::Walker.tick
  MoonAccess::Guide.tick
end

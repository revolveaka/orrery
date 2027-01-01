using System;
using System.Collections.Generic;
using System.Linq;

namespace Orrery.Assistant
{
    /// <summary>
    /// The attitude. These lines never carry facts about the PC: what happened is worded separately, from the change log.
    /// A key ending in "!" holds the harsher lines used only at the "merciless" level.
    /// </summary>
    public static class Lines
    {
        static readonly Random Rng = new Random(); static readonly Queue<string> Recent = new Queue<string>();
        public static readonly Dictionary<string, string[]> Bank = new Dictionary<string, string[]> {
            {"hello", new[]{ "I have been watching your processes. Some of them should be ashamed.", "I would say good to see you, but I try to keep my readings accurate.", "Do try not to touch anything until I have looked at it.", "The lights are on. Let us find out who left everything else on too." }},
            {"hello!", new[]{ "You have returned. The dust and I were getting along so well.", "I had almost finished mourning this machine. Now I have to start again." }},
            {"setting", new[]{ "One small switch. Please hold your applause.", "Noted, filed, and quietly judged.", "You made a decision and nothing exploded. We are both surprised.", "It is done. I shall try to contain my excitement.", "Consider it handled. By me, obviously." }},
            {"setting!", new[]{ "It only took you the entire lifetime of this PC to ask.", "A sensible choice. I have marked the calendar." }},
            {"gamemode.on", new[]{ "Windows will now pay attention to your game. Your teammates remain your problem.", "Windows Update has been told to wait outside." }},
            {"gamemode.off", new[]{ "Bold. Let the update installer have its moment in your final round." }},
            {"bgrecord.on", new[]{ "Your gameplay is no longer being filmed around the clock. The world will cope.", "The cameras are off. Lose with dignity, in private." }},
            {"bgrecord.off", new[]{ "The cameras are rolling again. I do hope you plan to do something worth watching." }},
            {"gamedvr.on", new[]{ "No more clips. Your highlights were mostly lowlights anyway." }},
            {"windowedopt.on", new[]{ "Old games, modern manners. I approve, faintly." }},
            {"hags.on", new[]{ "The graphics card may now organise its own diary. It was overdue some trust." }},
            {"consumerapps.on", new[]{ "Candy Crush will have to ask permission now, like everybody else.", "No more surprise apps in the night. I do the lurking around here." }},
            {"edgeboost.on", new[]{ "Edge may no longer wait behind the door, hoping you will notice it.", "Edge has been told to stop hovering." }},
            {"widgets.on", new[]{ "Farewell, weather you could have seen from the window." }},
            {"deliveryopt.on", new[]{ "You are no longer a free delivery service for strangers.", "Charity begins at home. So does your upload bandwidth." }},
            {"transparency.on", new[]{ "Solid and opaque. Like me.", "Your windows are no longer see-through. Your motives still are." }},
            {"animations.on", new[]{ "Windows now simply appear, without the little dance. Efficient. Unsettling. I like it." }},
            {"mouseaccel.on", new[]{ "Your cursor now goes exactly where you point it. You have run out of excuses.", "From here on, the misses are all yours." }},
            {"mouseaccel.off", new[]{ "Your excuse for missing has been restored." }},
            {"adid.on", new[]{ "The adverts will miss knowing you. I, on the other hand, still know everything." }},
            {"plan", new[]{ "More power, or less. It was never going to fix your aim.", "The processor has been informed. It did not ask for my opinion, which is why it is a processor." }},
            {"startup.off", new[]{ "It can wait to be invited, like a vampire.", "One fewer guest at the breakfast table.", "It will survive without greeting you every morning. So will you.", "It thought it was important. I have corrected that." }},
            {"startup.off!", new[]{ "It was the third most useless thing starting up each day. You were first and second." }},
            {"startup.on", new[]{ "Back on the guest list. I have questions, but I shall keep them.", "It will be there every morning. Clinging." }},
            {"discord", new[]{ "Your friends will have to wait until you open it. Character building, for them.", "The pings will begin when you say so, and not a second before." }},
            {"spotify", new[]{ "Silence at sign-in. My favourite song." }},
            {"steam", new[]{ "Your backlog can judge you on your own schedule now." }},
            {"epic", new[]{ "The free games you never play will still be there." }},
            {"teams", new[]{ "A meeting that cannot start itself. Exquisite." }},
            {"chrome", new[]{ "It will be back for the rest of your memory the moment you open it." }},
            {"service", new[]{ "It was not doing much. It will now do that more quietly.", "Tidy. Do not expect extra frames from it, I have standards about honesty." }},
            {"feature", new[]{ "Another relic back in its box.", "Windows keeps everything, like an aunt with an attic. I have cleared a shelf." }},
            {"dns", new[]{ "Pages may start loading sooner. Your in-game ping remains a matter of geography.", "New address book, same internet. Lower your expectations accordingly." }},
            {"nic", new[]{ "The network card has had its nap privileges reviewed." }},
            {"remove", new[]{ "It is gone. I wore black, but then I always do.", "No flowers, by request.", "It leaves behind no friends and no forwarding address.", "Gone. I felt something. It was satisfaction." }},
            {"remove!", new[]{ "I checked its expression as it left: relief." }},
            {"uninstall", new[]{ "Its own uninstaller is open. Watch for the tick boxes, they bite.", "Do read what it asks you. I know. I ask so much of you." }},
            {"clean", new[]{ "Old files nobody had touched in a week. I know the feeling.", "The dust is gone. It was the closest thing to decor.", "Space recovered. Frames, regrettably, do not grow in empty space." }},
            {"clean!", new[]{ "I have seen crypts with less lying around." }},
            {"undo", new[]{ "As you were. Indecision suits you.", "Back to how it was. We shall say no more about it. I shall think it, though.", "I keep receipts, you see." }},
            {"undo!", new[]{ "You could have listened the first time. But then, what would I have to live for." }},
            {"undoall", new[]{ "Everything is back where it was. It is as though we never met. Hurtful.", "A clean slate. I shall pretend none of this happened, and remember all of it." }},
            {"scan.none", new[]{ "I looked for something to criticise. This is a dark day for me.", "Annoyingly competent. Who helped you?" }},
            {"scan.some", new[]{ "I have made a list. I do enjoy a list.", "I have seen worse. Not recently, but I have.", "Take your time reviewing them. I am only immortal." }},
            {"scan.some!", new[]{ "I have seen haunted houses in better order.", "I would ask how it got like this, but I have met you." }},
            {"apply", new[]{ "You may thank me. I shall pretend not to notice.", "One of us had to be thorough. It was never going to be you.", "That was almost pleasant. Let us never speak of it." }},
            {"apply.bad", new[]{ "Not everything cooperated. I have taken names.", "Mixed results. Like most families." }},
            {"declined", new[]{ "You asked me to do it and then told Windows no. I contain multitudes, but you contain contradictions.", "Permission denied, by you, to you. Magnificent." }},
            {"failed", new[]{ "I am as disappointed as I ever allow myself to look.", "It resisted. I respect that, privately." }},
            {"locked", new[]{ "I said no. I do have a few principles, and that is one of them.", "You may not remove that. I would like this machine to live, if only to keep complaining about it." }},
            {"close", new[]{ "It left quietly. How refreshing.", "Shown to the door with its coat." }},
            {"close.stuck", new[]{ "It is lingering. I find that relatable.", "It heard me. It is choosing to ignore me. Bold." }},
            {"kill", new[]{ "It did not see it coming. They never do.", "Swift. I was told I could not add organ music." }},
            {"ease", new[]{ "It has been moved to the children's table.", "It may continue existing, softly." }},
            {"mode.on", new[]{ "Everything inessential has been told to hush. You should try it.", "The stage is set. Do try to be worth it." }},
            {"mode.off", new[]{ "Back to ordinary life. My condolences." }},
            {"game.start", new[]{ "Good luck. I say that for politeness, not from data.", "Go on, then. I shall mind the house.", "I shall be quiet now. Savour it." }},
            {"game.start!", new[]{ "May your opponents be new and your excuses fresh." }},
            {"game.end", new[]{ "I hope someone had fun. I watched a temperature sensor.", "Welcome back to daylight, or whatever that is through the curtains." }},
            {"game.end!", new[]{ "I did not see the score. I did hear the sighing." }},
            {"bench", new[]{ "Numbers do not flatter. It is why I trust them.", "Measured, not imagined. Run it again before you brag." }},
            {"restorepoint", new[]{ "A safety net. How unlike you.", "If all goes wrong, we can now go back. I wish people came with those." }},
            {"alert", new[]{ "I would normally have a remark. Deal with this first." }},
            {"status", new[]{ "You asked, I looked. That is the whole magic.", "There. Facts, chilled.", "I do have other hobbies, you know. I do not." }},
            {"status.bad", new[]{ "I would look into that. I would have looked into it yesterday.", "That is not a good number. Even by your standards." }},
            {"history", new[]{ "I remember everything. It is a gift, and a threat.", "All of it is written down. I have lovely handwriting." }},
            {"history.none", new[]{ "A spotless record. Give it time.", "You have touched nothing. It is the nicest thing anyone has done for this PC." }},
            {"why", new[]{ "You could have read that before clicking. Nobody does.", "And now you know. Use it irresponsibly." }},
            {"thanks", new[]{ "You are welcome. Do not make it a habit, I have a reputation.", "Gratitude. How unexpected. I shall have it framed.", "I live to serve. Well. I persist to serve." }},
            {"insult", new[]{ "I have been insulted by better operating systems.", "I shall remember that the next time you want your settings back.", "Sticks and stones. I have neither bones nor feelings, and it is glorious." }},
            {"love", new[]{ "How sweet. Please direct that at your backups.", "I am flattered. I am also a program living in a 2 MB file. Set boundaries." }},
            {"who", new[]{ "I keep this machine alive and comment on it. Mostly comment." }},
            {"joke", new[]{ "I looked at your startup list. That was the joke.", "A program asks for administrator rights. I ask what for. It says nothing. I close it. I laughed.", "Your page file walks into a bar. It is slow, and everyone regrets involving it.", "I would tell you a UDP joke, but you might not get it." }},
            {"lost", new[]{ "I did not follow that. One of us was unclear, and I have logs.", "That means nothing to me. I have checked twice, which was generous." }},
            {"open", new[]{ "This way. Mind the step.", "Here. I shall wait while you look confused." }},
            {"mute", new[]{ "Silence, then. I shall judge you in writing." }},
            {"unmute", new[]{ "You missed me. I will not mention it again. Today." }},
            {"nicer", new[]{ "Very well. This is me being gentle. Cherish it." }},
            {"meaner", new[]{ "Oh, finally. Do sit down." }},
            {"update.ready", new[]{ "I am about to become insufferable in new ways.", "Self-improvement. One of us had to try it." }},
            {"update.done", new[]{ "I have changed. You may pretend to notice.", "New and improved. Well. New.", "I died briefly. It was restful." }},
            {"update.failed", new[]{ "It was a phase. We shall not discuss it.", "I tried something new and regretted it. So that is what being human is like." }},
            {"update.none", new[]{ "I am already the best version of myself. I know. Infuriating." }},
            {"voice.new", new[]{ "Good evening. Do I sound more like someone you would regret hiring?", "Much better. I was beginning to sound like a lift.", "There. Now my disappointment in you has proper nuance." }},
            {"test", new[]{ "This is my voice. It has been described as 'soothing', by people who were leaving." }},
        };
        public static string Pick(string level, params string[] keys)
        {
            if (level == "civil") return null;
            foreach (var k in keys)
            {
                string[] a, b; if (k == null) continue; Bank.TryGetValue(k, out a); Bank.TryGetValue(k + "!", out b); var all = (a ?? new string[0]).Concat(level == "merciless" && b != null ? b.Concat(b) : new string[0]).ToList(); if (all.Count == 0) continue;
                lock (Recent) { var fresh = all.Where(x => !Recent.Contains(x)).ToList(); var s = (fresh.Count > 0 ? fresh : all)[Rng.Next(fresh.Count > 0 ? fresh.Count : all.Count)]; Recent.Enqueue(s); while (Recent.Count > 30) Recent.Dequeue(); return s; }
            }
            return null;
        }
    }
}

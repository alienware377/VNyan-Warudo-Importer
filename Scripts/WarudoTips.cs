using System.Collections.Generic;

namespace WarudoImporter
{
    // The "?" texts of the importer window and its two pop-up lists. Keyed by the name of the control
    // (or Tree_Hdr_<section> for a section heading). Plain words about what you SEE happen.
    public partial class WarudoImporterPlugin
    {
        static Dictionary<string, string> BuildTips()
        {
            Dictionary<string, string> d = new Dictionary<string, string>();

            // ---- section headings
            d["Tree_Hdr_start"] = "Pick a .warudo file, look at what is inside it and bring the model into VNyan. This is the part most people need. "
                + "Press Browse, then Analyze, then Import into VNyan.";
            d["Tree_Hdr_options"] = "Four switches and one slider that change how the model is prepared and how its hair and cloth physics are made. "
                + "The defaults are fine for most models. They are used the next time you press Analyze or Import into VNyan.";
            d["Tree_Hdr_chains"] = "The parts of the model that can sway, like hair, skirt, tail, ears and bust. Switch a whole kind on or off, or tick single parts in the list. "
                + "Works together with: Convert physics to DynamicBone (Options): it decides how the ticked parts are made to move.";
            d["Tree_Hdr_bones"] = "The 15 body bones VNyan needs to move a model (hips, spine, arms, legs and so on). A red row means the plugin could not find that bone by itself. "
                + "Press Pick on that row and choose the right one from the list.";
            d["Tree_Hdr_log"] = "What the plugin found and did, line by line: the mod name, the parts it read, warnings and errors. "
                + "It opens by itself when you press Analyze, Import or an Export button. Read it first when something does not look right.";
            d["Tree_Hdr_backup"] = "Back up saves a copy of this plugin's settings (your recent files list and your options). Restore puts one of your last backups back. "
                + "Both buttons are inside this section.";

            // ---- start here
            d["Button_Browse"] = "Opens a window to pick a .warudo file from your computer. As soon as you pick one it is opened and checked. "
                + "The next time it opens in the folder you used last. Works together with: Recent files (next to it): the same, from a short list.";
            d["Button_Recent"] = "Shows the last 8 .warudo files you loaded, with their folder and date. Press Load on a row to open that file again, just like Browse. "
                + "Works together with: Browse (next to it): every file you open there shows up in this list.";
            d["Button_Analyze"] = "Opens the chosen file and checks it, without changing the avatar you are using now. You see the cover picture and the model info, "
                + "and the Log fills with what was found. Press it again after you change an option or pick a bone by hand.";
            d["Button_Import"] = "Brings the checked model into VNyan, where it behaves like any avatar you load: tracking, expressions, hand gestures and your node graphs all work. "
                + "Your current avatar is swapped for it. Works together with: Analyze (above): press that first.";
            d["Button_ExportPhys"] = "Writes the hair and cloth setup as a physbones.json file for the PhysBones plugin. Open that plugin and press Reload to use it. "
                + "Works together with: Convert physics to DynamicBone (Options): keep that off if you use this file, or the same hair is moved twice and jitters.";
            d["Button_ExportVsf"] = "Saves the model as a normal .vsfavatar file that VNyan can load with its own Load Avatar button, with no plugin needed. "
                + "It asks for a folder to save in, and the first time for a Unity project. It needs the Unity editor and can take several minutes. Watch the Log.";

            // ---- options
            d["Toggle_StripAnimators"] = "On: extra animation players hidden inside the model are removed, so they cannot fight VNyan over the body pose. "
                + "Off: they stay, and the model may twitch or freeze in a pose. Leave it on unless you are hunting a problem. Takes effect on Analyze.";
            d["Toggle_DisableConstraints"] = "On: the little helpers that were built into the model for another program (they pull bones to follow other bones) are switched off. "
                + "Off: they stay on, and limbs or hair can be yanked out of place. Leave it on unless a part stops following. Takes effect on Analyze.";
            d["Toggle_GenColliders"] = "On: invisible body shapes (head, chest, hips, arms, legs) are made so hair and skirts do not sink into the body. "
                + "Off: they pass through it. Works together with: Physics scale (Options): it makes those shapes bigger or smaller.";
            d["Toggle_ConvertDynBone"] = "On: the model's own hair and cloth physics is turned into VNyan's built-in swaying when you press Import, so it moves right away with nothing else installed. "
                + "Off: it stays still. Turn it off when you use the physbones.json file with the PhysBones plugin instead.";
            d["Slider_PhysScale"] = "Makes every invisible body shape and every hair or cloth thickness bigger or smaller. Higher: bigger, for a tall model. Lower: smaller, for a small or chibi model. "
                + "It is set for you from the leg length when you Analyze. Works together with: Generate body colliders (Options): it only changes those shapes while that is on.";
            d["Value_PhysScale"] = "Type an exact number for Physics scale and press Enter, for example 1 for normal size or 0.5 for half. "
                + "The slider follows. Numbers outside the slider's range are pulled back inside it.";

            // ---- sway chains
            d["Toggle_Hair"] = "Hair strands. On: hair found in the model is made to sway. Off: all hair is left out and stays still. The list below shows the change after you press Analyze again.";
            d["Toggle_Skirt"] = "Skirt and cloth parts. On: they are made to sway. Off: all skirt parts are left out and stay still. The list below shows the change after you press Analyze again.";
            d["Toggle_Tail"] = "Tail parts. On: the tail is made to sway. Off: the tail is left out and stays still. The list below shows the change after you press Analyze again.";
            d["Toggle_Ears"] = "Ear parts, like floppy or fluffy ears. On: they are made to sway. Off: the ears are left out and stay still. The list below shows the change after you press Analyze again.";
            d["Toggle_Breast"] = "Bust parts. On: they are made to jiggle softly. Off: they are left out and stay still. The list below shows the change after you press Analyze again.";
            d["Toggle_Misc"] = "Everything else that was found swaying, like ribbons, accessories or loose cloth. On: made to sway. Off: left out. The list below shows the change after you press Analyze again.";
            d["Button_ChainsAll"] = "Ticks every part in the list below at once. Works together with: the group switches above (Sway chains): those decide which parts show up at all.";
            d["Button_ChainsNone"] = "Unticks every part in the list below at once, so nothing sways. You can then tick back only the few you want.";

            // ---- back up and restore
            d["Btn_Backup"] = "Saves a copy of this plugin's settings right now (recent files, options). You can keep many; the newest ones are kept and old ones are cleaned away by themselves. "
                + "A short message appears next to the buttons.";
            d["Btn_Restore"] = "Shows your latest backups. Pick one and the plugin puts it back the next time VNyan starts, so restart VNyan to see it. "
                + "Your current settings are saved as a backup first, so nothing is lost.";

            // ---- recent files list
            d["Recent_Title"] = "The last 8 .warudo files you loaded, newest first. Press Load on a row to open that file as if you had picked it with Browse. "
                + "The x on a row only takes it off this list, your file is never touched. A grey row means the file was moved or deleted.";
            d["Recent_Close"] = "Closes this list and takes you back to the window. No file is loaded and nothing is changed.";
            d["Recent_Load"] = "Opens this file right away, just as if you had picked it with Browse. The list closes and the file is checked. "
                + "It is greyed out when the file was moved or deleted.";
            d["Recent_Remove"] = "Takes this one row off the list. Your file stays where it is and is not touched. You can load it again with Browse later.";
            d["Recent_Clear"] = "Empties the whole list. The files themselves stay where they are. The list fills up again as you load files.";

            // ---- bone picker
            d["Label_PickerTitle"] = "Choose which part of the model is the bone named in the title. Press a name to pick it, then the model is checked again. "
                + "The list shows every part of the model except the meshes. Close it with the X to change nothing.";

            return d;
        }
    }
}

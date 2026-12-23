#include "nss/nps.nss"

chapter main
{
	$SYSTEM_nps_nested = false;
	NpsBackdrop(600);
	$SYSTEM_nps_nested = true;
	NpsLabel("NpsMenuSave", 350, 140, "SAVE");
	NpsLabel("NpsMenuLoad", 350, 190, "LOAD");
	NpsLabel("NpsMenuBacklog", 350, 240, "BACKLOG");
	NpsLabel("NpsMenuSkip", 350, 290, "SKIP");
	NpsLabel("NpsMenuAuto", 350, 340, "AUTO");
	NpsLabel("NpsMenuTitle", 350, 390, "TITLE");
	NpsLabel("NpsMenuClose", 350, 440, "BACK");
	$NpsMenuPick = 0;
	select{
		if($SYSTEM_r_button_down || $SYSTEM_keydown_m){
			$SYSTEM_r_button_down = false;
			$SYSTEM_keydown_m = false;
			break;
		}
		case NpsMenuSave{ $NpsMenuPick = 1; }
		case NpsMenuLoad{ $NpsMenuPick = 2; }
		case NpsMenuBacklog{ $NpsMenuPick = 3; }
		case NpsMenuSkip{ $NpsMenuPick = 4; }
		case NpsMenuAuto{ $NpsMenuPick = 5; }
		case NpsMenuTitle{ $NpsMenuPick = 6; }
		case NpsMenuClose{ $NpsMenuPick = 0; }
	}
	Delete("NpsMenu*");
	if($NpsMenuPick == 1){ call_chapter nss/sys_save.nss; }
	else if($NpsMenuPick == 2){ call_chapter nss/sys_load.nss; }
	else if($NpsMenuPick == 3){ call_chapter nss/sys_backlog.nss; }
	else if($NpsMenuPick == 4){ call_chapter nss/sys_skip.nss; }
	else if($NpsMenuPick == 5){ call_chapter nss/sys_auto.nss; }
	else if($NpsMenuPick == 6){ call_chapter nss/sys_reset.nss; }
	$SYSTEM_nps_nested = false;
	NpsBackdropEnd();
}

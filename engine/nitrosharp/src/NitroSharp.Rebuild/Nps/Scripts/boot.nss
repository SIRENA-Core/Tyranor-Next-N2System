#include "nss/nps.nss"
#include "nss/nps_settings.nss"

function NpsTitleButton($NpsName, $NpsX, $NpsY, $NpsOut, $NpsOver)
{
	CreateChoice($NpsName);
	CreateTexture($NpsName + "/MouseUsual/image", 1000, $NpsX, $NpsY, $NpsOut);
	CreateTexture($NpsName + "/MouseOver/image", 1000, $NpsX, $NpsY, $NpsOver);
}

function NpsTitle()
{
	$SYSTEM_skip = false;
	$SYSTEM_text_auto = false;
	$SYSTEM_menu_lock = true;
	NpsStopSound(0);
	NpsPlayMusic($NpsTitleMusic, 800, true);
	NpsWipeBegin(700);
	NpsClear();
	NpsPicture("NpsBackground", 100, $NpsTitleBackground, 1000);
	NpsTitleButton("NpsTitleStart", $NpsStartX, $NpsStartY, $NpsStartOut, $NpsStartOver);
	NpsTitleButton("NpsTitleLoad", $NpsLoadX, $NpsLoadY, $NpsLoadOut, $NpsLoadOver);
	NpsTitleButton("NpsTitleExit", $NpsExitX, $NpsExitY, $NpsExitOut, $NpsExitOver);
	SetNextFocus("NpsTitleStart", "NpsTitleLoad", DOWN);
	SetNextFocus("NpsTitleLoad", "NpsTitleExit", DOWN);
	SetNextFocus("NpsTitleExit", "NpsTitleStart", DOWN);
	SetNextFocus("NpsTitleStart", "NpsTitleExit", UP);
	SetNextFocus("NpsTitleLoad", "NpsTitleStart", UP);
	SetNextFocus("NpsTitleExit", "NpsTitleLoad", UP);
	NpsWipeEnd(700);

	$NpsPicked = 0;
	while($NpsPicked == 0){
		select{
			case NpsTitleStart{ $NpsPicked = 1; }
			case NpsTitleLoad{ $NpsPicked = 2; }
			case NpsTitleExit{ $NpsPicked = 3; }
		}
		NpsClick();
		if($NpsPicked == 2){
			// Loading replaces everything, this script included; coming back means it was cancelled.
			call_chapter nss/sys_load.nss;
			$NpsPicked = 0;
		}
	}
	Delete("NpsTitle*");
	$SYSTEM_menu_lock = false;
}

chapter main
{
	#SYSTEM_save_thumbnail_width = 100;
	#SYSTEM_save_thumbnail_height = 75;
	$SYSTEM_backlog_row_max = 14;
	$SYSTEM_backlog_position_x = 60;
	$SYSTEM_backlog_position_y = 60;
	$SYSTEM_backlog_row_interval = 34;
	SetShortcut("M", "nss/sys_menu.nss");
	SetShortcut("S", "nss/sys_save.nss");
	SetShortcut("L", "nss/sys_load.nss");
	SetShortcut("B", "nss/sys_backlog.nss");
	SetShortcut("T", "nss/sys_reset.nss");
	SetShortcut("N", "nss/sys_skip.nss");
	SetShortcut("A", "nss/sys_auto.nss");
	SetShortcut("Q", "nss/sys_quicksave.nss");
	SetShortcut("P", "nss/sys_quickload.nss");
	NpsSettings();
	NpsColor("NpsBackground", 100, "#000000", 1000);
	// "Back to title" loads this state.
	Save(9999);

	while(1){
		ClearBacklog();
		NpsTitle();
		if($NpsPicked == 3){ Exit(); Wait(1000); }
		else{
			NpsStopMusic(2000);
			NpsColor("NpsBackground", 100, "#000000", 1000);
			call_chapter $NpsStartScript;
			NpsStopMusic(0);
		}
	}
}

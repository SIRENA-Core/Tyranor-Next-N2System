#include "nss/nps.nss"

chapter main
{
	NpsBackdrop(800);
	SetFont($NpsFont, 20, #FFFFFF, #000000, 500, AROUND);
	CreateBacklog("NpsLogText", 21010);
	NpsLabel("NpsLogClose", 680, 556, "BACK");
	select{
		if($SYSTEM_r_button_down || $SYSTEM_keydown_b){
			$SYSTEM_r_button_down = false;
			$SYSTEM_keydown_b = false;
			break;
		}
		case NpsLogClose{ }
	}
	Delete("NpsLog*");
	NpsBackdropEnd();
}

#include "nss/nps.nss"

chapter main
{
	if(!$SYSTEM_menu_lock){
		NpsBackdrop(800);
		$NpsSaving = true;
		while($NpsSaving){
			NpsSlots("SAVE");
			if($NpsPick == 0){ $NpsSaving = false; }
			else{
				$NpsSlot = $NpsPick;
				Save($NpsSlot);
				DateTime($NpsYear, $NpsMonth, $NpsDay, $NpsHour, $NpsMinute, $NpsSecond);
				$NpsStamp = $GameName + String("<BR>%04d/%02d/%02d %02d:%02d", $NpsYear, $NpsMonth, $NpsDay, $NpsHour, $NpsMinute);
				WriteFile("__savedata__/" + String("%04d", $NpsSlot) + "/title.txt", $NpsStamp);
			}
		}
		NpsBackdropEnd();
	}
}

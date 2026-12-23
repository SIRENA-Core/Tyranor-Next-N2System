#include "nss/nps.nss"

chapter main
{
	NpsBackdrop(800);
	$NpsLoading = true;
	while($NpsLoading){
		NpsSlots("LOAD");
		if($NpsPick == 0){ $NpsLoading = false; }
		else if(ExistSave($NpsPick)){
			Load($NpsPick);
			// Runs on only when the slot could not be read.
			Wait(100);
		}
	}
	NpsBackdropEnd();
}

chapter main
{
	if(!$SYSTEM_menu_lock){
		if($SYSTEM_skip){ $SYSTEM_skip = false; }
		else{ $SYSTEM_skip = true; $SYSTEM_text_auto = false; }
	}
}

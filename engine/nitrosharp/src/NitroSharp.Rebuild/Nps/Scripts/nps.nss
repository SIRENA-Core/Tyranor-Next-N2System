// Runtime of translated NPS scripts. NpsTranslator generates the calls.

// The back key opens the menu only while text is on screen. When it comes between two texts, as it
// mostly does while skipping, it stops the skipping instead of getting lost.
function NpsTakeBack()
{
	if($SYSTEM_r_button_down){
		$SYSTEM_r_button_down = false;
		$SYSTEM_skip = false;
	}
}

// Pictures. They change between NpsWipeBegin and NpsWipeEnd, behind a copy of the screen.

function NpsWipeBegin($NpsTime)
{
	NpsTakeBack();
	$NpsCovered = false;
	if($NpsTime > 0 && !$SYSTEM_skip && !$SYSTEM_keydown_ctrl){
		// One frame without the text window, which is what the copy must show.
		Wait(16);
		CreateTexture("NpsCover", 15000, 0, 0, SCREEN);
		$NpsCovered = true;
	}
}

function NpsWipeEnd($NpsTime)
{
	if($NpsCovered){
		Fade("NpsCover", $NpsTime, 0, null, true);
		Delete("NpsCover");
		$NpsCovered = false;
	}
}

function NpsPicture($NpsName, $NpsPriority, $NpsSource, $NpsOpacity)
{
	Delete($NpsName);
	CreateTexture($NpsName, $NpsPriority, 0, 0, $NpsSource);
	if($NpsOpacity != 1000){ Fade($NpsName, 0, $NpsOpacity, null, false); }
}

function NpsColor($NpsName, $NpsPriority, $NpsSource, $NpsOpacity)
{
	Delete($NpsName);
	CreateColor($NpsName, $NpsPriority, 0, 0, 800, 600, $NpsSource);
	if($NpsOpacity != 1000){ Fade($NpsName, 0, $NpsOpacity, null, false); }
}

function NpsFigure($NpsName, $NpsPriority, $NpsCenter, $NpsSource)
{
	Delete($NpsName);
	CreateTexture($NpsName, $NpsPriority, 0, 0, $NpsSource);
	$NpsFigureX = $NpsCenter - Integer(ImageHorizon($NpsName) / 2);
	$NpsFigureY = 600 - ImageVertical($NpsName);
	Move($NpsName, 0, $NpsFigureX, $NpsFigureY, null, false);
}

function NpsClear()
{
	Delete("NpsLayer1");
	Delete("NpsLeft");
	Delete("NpsCenter");
	Delete("NpsRight");
	Delete("NpsLayer2");
	Delete("NpsLayer3");
}

function NpsWhiteout($NpsTime)
{
	if(!$SYSTEM_skip && !$SYSTEM_keydown_ctrl){
		CreateColor("NpsWhite", 15000, 0, 0, 800, 600, WHITE);
		Wait($NpsTime);
		Delete("NpsWhite");
	}
}

function NpsWait($NpsTime)
{
	if(!$SYSTEM_skip && !$SYSTEM_keydown_ctrl){ Wait($NpsTime); }
}

// Text.

function NpsSetBox($NpsLeft, $NpsTop, $NpsWidth, $NpsHeight)
{
	$NpsBoxX = $NpsLeft;
	$NpsBoxY = $NpsTop;
	$NpsBoxW = $NpsWidth;
	$NpsBoxH = $NpsHeight;
}

function NpsText()
{
	NpsTakeBack();
	$NpsBackY = $NpsBoxY - 10;
	$NpsBackH = $NpsBoxH + 20;
	$NpsTextX = $NpsBoxX + 10;
	$NpsTextW = $NpsBoxW - 20;
	CreateColor("NpsBoxBack", 10000, $NpsBoxX, $NpsBackY, $NpsBoxW, $NpsBackH, BLACK);
	Fade("NpsBoxBack", 0, 500, null, false);
	CreateWindow("NpsBox", 10010, $NpsTextX, $NpsBackY, $NpsTextW, $NpsBackH, true);
	SetAlias("NpsBox", "NpsBox");
	$NpsBlock = $SYSTEM_present_text;
	LoadText("main", $SYSTEM_present_preprocess, $NpsBlock, $NpsTextW, $NpsBackH, 0, 34);
	Move($NpsBlock, 0, 0, 15, null, false);
	Request($NpsBlock, NoIcon);
	Request($NpsBlock, Enter);
	WaitText($NpsBlock, null);
	Delete("NpsBox");
	Delete("NpsBoxBack");
}

// Sound: one piece of music and one effect at a time.

function NpsPlayMusic($NpsSource, $NpsTime, $NpsLoop)
{
	Delete("NpsMusic");
	CreateSound("NpsMusic", BGM, $NpsSource);
	NpsPlay("NpsMusic", $NpsTime, $NpsLoop);
}

function NpsPlaySound($NpsSource, $NpsTime, $NpsLoop)
{
	Delete("NpsSound");
	CreateSound("NpsSound", SE, $NpsSource);
	NpsPlay("NpsSound", $NpsTime, $NpsLoop);
}

function NpsPlay($NpsName, $NpsTime, $NpsLoop)
{
	SetLoop($NpsName, $NpsLoop);
	if($NpsTime > 0){ SetVolume($NpsName, 0, 0, null); }
	Request($NpsName, Play);
	SetVolume($NpsName, $NpsTime, 1000, null);
}

function NpsStopMusic($NpsTime)
{
	NpsStop("NpsMusic", $NpsTime);
}

function NpsStopSound($NpsTime)
{
	NpsStop("NpsSound", $NpsTime);
}

function NpsStop($NpsName, $NpsTime)
{
	if($NpsTime > 0){ SetVolume($NpsName, $NpsTime, 0, null); }
	else{ Delete($NpsName); }
}

// The staff roll: 7500 pixels in the time of the song, then the end card until a key.

function NpsCreditsAdd($NpsName, $NpsSource)
{
	CreateTexture($NpsName, 1000, 0, 0, $NpsSource);
	$NpsRollX = 400 - Integer(ImageHorizon($NpsName) / 2);
	Move($NpsName, 0, $NpsRollX, $NpsRollY, null, false);
	$NpsRollEnd = $NpsRollY - 7500;
	Move($NpsName, $NpsRollTime, $NpsRollX, $NpsRollEnd, null, false);
	$NpsRollY = $NpsRollY + ImageVertical($NpsName) + 100;
}

function NpsCredits()
{
	$SYSTEM_skip = false;
	$SYSTEM_menu_lock = true;
	NpsClear();
	NpsColor("NpsBackground", 100, "#000000", 1000);
	$NpsRollTime = RemainTime("NpsMusic");
	if($NpsRollTime < 50000){ $NpsRollTime = 50000; }
	$NpsRollY = 650;
	NpsCreditsLoad();
	// $NpsRollY is now the lower end of the roll.
	$NpsRollLast = $NpsRollTime;
	if($NpsRollY < 7500){ $NpsRollLast = Integer(($NpsRollTime / 7500) * $NpsRollY); }
	Wait($NpsRollLast);
	Delete("NpsRoll*");
	if($NpsCreditsEnd != ""){
		NpsWipeBegin(1000);
		NpsPicture("NpsBackground", 100, $NpsCreditsEnd, 1000);
		NpsWipeEnd(1000);
	}
	WaitKey();
	$SYSTEM_menu_lock = false;
}

// Screens the original executable drew itself.

// The story is not drawn behind a system menu, so the menu shows a copy of the screen. A screen
// opened from the menu keeps the menu's copy.
function NpsBackdrop($NpsShade)
{
	if(!$SYSTEM_nps_nested){ CreateTexture("NpsScreen", 19000, 0, 0, SCREEN); }
	Delete("NpsShade");
	CreateColor("NpsShade", 20000, 0, 0, 800, 600, BLACK);
	Fade("NpsShade", 0, $NpsShade, null, false);
}

function NpsBackdropEnd()
{
	Delete("NpsShade");
	if(!$SYSTEM_nps_nested){ Delete("NpsScreen"); }
}

function NpsLabel($NpsName, $NpsX, $NpsY, $NpsLabelText)
{
	CreateChoice($NpsName);
	// "hit" is where the choice takes the pointer: larger than the word, for fingers.
	$NpsPart = $NpsName + "/MouseUsual/hit";
	$NpsHitX = $NpsX - 20;
	$NpsHitY = $NpsY - 11;
	CreateColor($NpsPart, 21000, $NpsHitX, $NpsHitY, 140, 48, BLACK);
	Request($NpsPart, Erase);
	$NpsPart = $NpsName + "/MouseUsual/text";
	SetFont($NpsFont, 22, #C0C0C0, #000000, 500, AROUND);
	CreateText($NpsPart, 21020, $NpsX, $NpsY, Auto, Auto, $NpsLabelText);
	Request($NpsPart, PushText);
	$NpsPart = $NpsName + "/MouseOver/text";
	SetFont($NpsFont, 22, #FFFFFF, #903030, 500, AROUND);
	CreateText($NpsPart, 21020, $NpsX, $NpsY, Auto, Auto, $NpsLabelText);
	Request($NpsPart, PushText);
	SetFont($NpsFont, 22, #FFFFFF, #000000, 500, AROUND);
}

function NpsClick()
{
	if($NpsClickSound != ""){
		Delete("NpsClickSound");
		CreateSound("NpsClickSound", SE, $NpsClickSound);
		Request("NpsClickSound", Play);
	}
}

// Ten slots in two columns, slot numbers 1 to 10.
function NpsSlot($NpsNumber)
{
	$NpsSlotColumn = Integer(($NpsNumber - 1) / 5);
	$NpsSlotX = 40 + $NpsSlotColumn * 370;
	$NpsSlotRow = ($NpsNumber - 1) - ($NpsSlotColumn * 5);
	$NpsSlotY = 70 + ($NpsSlotRow * 92);
	$NpsTextX = $NpsSlotX + 120;
	$NpsSlotDir = "__savedata__/" + String("%04d", $NpsNumber);
	$NpsSlotName = "NpsSlot" + $NpsNumber;
	CreateChoice($NpsSlotName);
	CreateColor($NpsSlotName + "/MouseUsual/back", 21000, $NpsSlotX, $NpsSlotY, 350, 84, #202020);
	CreateColor($NpsSlotName + "/MouseOver/back", 21000, $NpsSlotX, $NpsSlotY, 350, 84, #703030);
	$NpsSlotText = "NO DATA";
	if(ExistSave($NpsNumber)){
		$NpsSlotText = ReadFile($NpsSlotDir + "/title.txt");
		$NpsThumbX = $NpsSlotX + 4;
		$NpsThumbY = $NpsSlotY + 4;
		CreateTexture($NpsSlotName + "/thumb", 21010, $NpsThumbX, $NpsThumbY, $NpsSlotDir + "/thum.npf");
	}
	$NpsTextY = $NpsSlotY + 12;
	CreateText($NpsSlotName + "/title", 21020, $NpsTextX, $NpsTextY, 226, Auto, String("%02d  ", $NpsNumber) + $NpsSlotText);
	Request($NpsSlotName + "/title", PushText);
}

function NpsSlots($NpsHeading)
{
	SetFont($NpsFont, 24, #FFFFFF, #000000, 500, AROUND);
	CreateText("NpsSlotHead", 21020, 40, 24, Auto, Auto, $NpsHeading);
	Request("NpsSlotHead", PushText);
	SetFont($NpsFont, 16, #FFFFFF, #000000, 500, AROUND);
	$NpsCount = 1;
	while($NpsCount <= 10){
		NpsSlot($NpsCount);
		$NpsCount = $NpsCount + 1;
	}
	NpsLabel("NpsSlotClose", 680, 556, "BACK");

	$NpsPick = 0;
	select{
		if($SYSTEM_r_button_down){ $SYSTEM_r_button_down = false; break; }
		case NpsSlot1{ $NpsPick = 1; }
		case NpsSlot2{ $NpsPick = 2; }
		case NpsSlot3{ $NpsPick = 3; }
		case NpsSlot4{ $NpsPick = 4; }
		case NpsSlot5{ $NpsPick = 5; }
		case NpsSlot6{ $NpsPick = 6; }
		case NpsSlot7{ $NpsPick = 7; }
		case NpsSlot8{ $NpsPick = 8; }
		case NpsSlot9{ $NpsPick = 9; }
		case NpsSlot10{ $NpsPick = 10; }
		case NpsSlotClose{ $NpsPick = 0; }
	}
	Delete("NpsSlot*");
}

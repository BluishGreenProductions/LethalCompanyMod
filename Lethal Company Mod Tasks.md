### MVP

* **Difficulty Tweak**: When creating a lobby, on the main menu screen, give the user the ability to change the following:  
  * Give the user a checkbox list of Ship Upgrades to start with  
    * Include only functional ship upgrades, not decorations  
  * Ability to define the starting cash amount  
  * The ability to pick the starting quota  
  * Scrap lost on wipe toggle (whether all scrap is lost if all employees die)  
  * Equipment lost on death toggle (when an employee dies, do they keep their equipment?)  
  * Adjustable financial penalty for player death  
    * Separate thresholds for whether the player’s body is recovered  
    * Death penalty "thresholds": Separate percentages for unrecovered (0–100%) vs. recovered (0–100%) bodies  
* **Player UI**:  
  * Scrap in the player’s inventory displays its;  
    * Value over-top the square container, anchored to the bottom-right corner  
    * Weight is shown over the top-left corner  
  * **Middle of screen dot**: (For accessibility)  
    * This is a small white dot normally  
    * When the player is in range to interact, pick up an item, etc. it switches to a ring  
  * If the player has a full inventory and attempts to “pick up” a new scrap item, it will automatically swap it for the lowest value item in their inventory (only if the new item has a higher value)  
    * The Middle of screen dot becomes a “swap” icon (two circular arrows pointing at each other)  
  * When on the ship, display the total value of all scrap to the right of the clock  
* **Selling tweaks**: (Assume the company’s Daily buying rate still applies)  
  * Keys sell for 3  
  * Tool items the player purchased sell for half the cost they were purchased for  
    * If a tool was bought on sale at the terminal, it refunds half of the sale price actually paid
